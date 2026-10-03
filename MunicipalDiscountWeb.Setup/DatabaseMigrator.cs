using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace MunicipalDiscountWeb.Setup;

/// <summary>
/// Builds and upgrades the ONE database the three apps share, from the
/// numbered scripts in &lt;package&gt;\Database\Migrations (kept in the
/// MonicipalYBD repo, Database\Migrations; see its CLAUDE.md, Database Changes).
///
///   1. The database is created when missing — always Hebrew_CI_AS, whatever
///      the server's default, so Hebrew sorts and compares the same everywhere.
///   2. tbDbSchemaVersions records every script applied (name, when, package
///      version, run/baseline). A script never runs twice.
///   3. A database from before versioning (it has tables but no record) is
///      not rebuilt: every object 0001 creates must already be there, and then
///      0001 and 0002 are recorded as "baseline". Anything missing stops the
///      install with the list.
///   4. Pending scripts run in name order, each in ONE transaction with its
///      record — a failing script leaves the database as it was.
///   5. Finally every object in schema_objects.txt must exist.
/// </summary>
public sealed class DatabaseMigrator
{
    public const string Collation = "Hebrew_CI_AS";
    private const string ManifestFile = "schema_objects.txt";
    private static readonly string[] BaselineScripts = { "0001_initial_schema.sql", "0002_seed_data.sql" };

    private readonly Action<string> _log;

    public DatabaseMigrator(Action<string> log) => _log = log;

    public sealed record Result(bool Created, bool Baselined, IReadOnlyList<string> Applied);

    public Result Run(string server, string database, string user, string password,
                      string migrationsFolder, string? packageVersion)
    {
        if (!Directory.Exists(migrationsFolder))
            throw new InvalidOperationException($"תיקיית סקריפטי מסד הנתונים לא נמצאה:\n{migrationsFolder}");

        var scripts = Directory.GetFiles(migrationsFolder, "*.sql")
            .Where(f => Regex.IsMatch(Path.GetFileName(f), @"^\d{4}_.+\.sql$", RegexOptions.IgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (scripts.Count == 0)
            throw new InvalidOperationException($"אין סקריפטים בתיקייה:\n{migrationsFolder}");

        bool created = EnsureDatabase(server, database, user, password);

        using var conn = new SqlConnection(Cs(server, database, user, password));
        conn.Open();
        EnsureVersionTable(conn);

        var applied = AppliedScripts(conn);
        bool baselined = false;

        if (applied.Count == 0 && HasOtherTables(conn))
        {
            Baseline(conn, migrationsFolder, packageVersion);
            applied = AppliedScripts(conn);
            baselined = true;
        }

        var ran = new List<string>();
        foreach (string path in scripts)
        {
            string name = Path.GetFileName(path);
            if (applied.Contains(name)) continue;
            RunScript(conn, path, packageVersion);
            ran.Add(name);
            _log($"הורץ: {name}");
        }
        if (ran.Count == 0) _log("מסד הנתונים מעודכן — אין סקריפטים חדשים להרצה");

        Verify(conn, migrationsFolder);
        return new Result(created, baselined, ran);
    }

    // ── 1. the database ───────────────────────────────────────────────────

    private bool EnsureDatabase(string server, string database, string user, string password)
    {
        if (!Regex.IsMatch(database, @"^[A-Za-z0-9_\-]+$"))
            throw new InvalidOperationException($"שם מסד נתונים לא חוקי: '{database}' (אותיות לועזיות, ספרות, _ או - בלבד)");

        using var master = new SqlConnection(Cs(server, "master", user, password));
        master.Open();

        using (var check = new SqlCommand("SELECT DB_ID(@db)", master))
        {
            check.Parameters.AddWithValue("@db", database);
            if (check.ExecuteScalar() is not DBNull and not null) return false;
        }

        using (var create = new SqlCommand($"CREATE DATABASE [{database}] COLLATE {Collation}", master))
        {
            create.CommandTimeout = 300;
            create.ExecuteNonQuery();
        }
        _log($"נוצר מסד נתונים חדש: {database} ({Collation})");
        return true;
    }

    // ── 2. the record of applied scripts ──────────────────────────────────

    private static void EnsureVersionTable(SqlConnection conn)
    {
        const string sql = @"
            IF OBJECT_ID('dbo.tbDbSchemaVersions', 'U') IS NULL
            CREATE TABLE dbo.tbDbSchemaVersions (
                ScriptName  NVARCHAR(200) NOT NULL CONSTRAINT PK_tbDbSchemaVersions PRIMARY KEY,
                AppliedAt   DATETIME2(0)  NOT NULL CONSTRAINT DF_tbDbSchemaVersions_AppliedAt DEFAULT SYSDATETIME(),
                AppVersion  NVARCHAR(20)  NULL,
                Mode        NVARCHAR(20)  NOT NULL   -- 'run' or 'baseline'
            );";
        using var cmd = new SqlCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    private static HashSet<string> AppliedScripts(SqlConnection conn)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = new SqlCommand("SELECT ScriptName FROM dbo.tbDbSchemaVersions", conn);
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) set.Add(rd.GetString(0));
        return set;
    }

    private static void Record(SqlConnection conn, SqlTransaction? tx, string name, string? version, string mode)
    {
        using var cmd = new SqlCommand(
            "INSERT INTO dbo.tbDbSchemaVersions (ScriptName, AppVersion, Mode) VALUES (@n, @v, @m)", conn, tx);
        cmd.Parameters.AddWithValue("@n", name);
        cmd.Parameters.AddWithValue("@v", (object?)version ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@m", mode);
        cmd.ExecuteNonQuery();
    }

    // ── 3. a database from before versioning ──────────────────────────────

    private static bool HasOtherTables(SqlConnection conn)
    {
        using var cmd = new SqlCommand(
            "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0 AND name NOT IN ('tbDbSchemaVersions', 'sysdiagrams')", conn);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    private void Baseline(SqlConnection conn, string folder, string? version)
    {
        string first = Path.Combine(folder, BaselineScripts[0]);
        if (!File.Exists(first))
            throw new InvalidOperationException($"חסר הסקריפט {BaselineScripts[0]}");

        var expected = ObjectsCreatedBy(File.ReadAllText(first));
        var missing = expected.Where(o => !ObjectExists(conn, o.Type, o.Name)).Select(o => $"{o.Type} {o.Name}").ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException(
                "מסד הנתונים הקיים אינו תואם למבנה הבסיס ולכן לא ניתן לעדכן אותו אוטומטית.\nחסר:\n  " +
                string.Join("\n  ", missing));

        foreach (string s in BaselineScripts)
            if (File.Exists(Path.Combine(folder, s)))
                Record(conn, null, s, version, "baseline");
        _log("מסד נתונים קיים — המבנה נבדק ונרשם כבסיס (0001, 0002 לא הורצו עליו)");
    }

    // ── 4. running a script ───────────────────────────────────────────────

    // A batch separator: a line holding only GO (optionally a trailing comment).
    private static readonly Regex GoLine = new(@"^[ \t]*GO[ \t]*(?:--[^\r\n]*)?\r?$",
        RegexOptions.IgnoreCase | RegexOptions.Multiline);

    public static List<string> SplitBatches(string sql) =>
        GoLine.Split(sql)
            .Select(b => b.Trim())
            .Where(b => b.Length > 0 && !IsOnlyComments(b))
            .ToList();

    private static void RunScript(SqlConnection conn, string path, string? version)
    {
        string name = Path.GetFileName(path);
        var batches = SplitBatches(File.ReadAllText(path));

        using var tx = conn.BeginTransaction();
        int n = 0;
        try
        {
            foreach (string batch in batches)
            {
                n++;
                using var cmd = new SqlCommand(batch, conn, tx) { CommandTimeout = 0 };
                cmd.ExecuteNonQuery();
            }
            Record(conn, tx, name, version, "run");
            tx.Commit();
        }
        catch (SqlException ex)
        {
            try { tx.Rollback(); } catch { }
            throw new InvalidOperationException(
                $"הסקריפט {name} נכשל (חלק {n} מתוך {batches.Count}) — מסד הנתונים הוחזר למצבו הקודם.\n\n({ex.Number}) {ex.Message}");
        }
    }

    private static bool IsOnlyComments(string batch) =>
        batch.Split('\n').All(l => l.Trim().Length == 0 || l.TrimStart().StartsWith("--"));

    // ── 5. verifying ──────────────────────────────────────────────────────

    private void Verify(SqlConnection conn, string folder)
    {
        string manifest = Path.Combine(folder, ManifestFile);
        if (!File.Exists(manifest))
            throw new InvalidOperationException($"חסר הקובץ {ManifestFile} בתיקיית הסקריפטים");

        var missing = new List<string>();
        int total = 0;
        foreach (string line in File.ReadAllLines(manifest))
        {
            var parts = line.Split('\t');
            if (parts.Length != 2) continue;
            total++;
            string type = parts[0].Trim(), name = parts[1].Trim();
            if (name.StartsWith("dbo.", StringComparison.OrdinalIgnoreCase)) name = name.Substring(4);
            if (!ObjectExists(conn, type, name)) missing.Add($"{type} {name}");
        }

        if (missing.Count > 0)
            throw new InvalidOperationException("מסד הנתונים אינו שלם. חסר:\n  " + string.Join("\n  ", missing));
        _log($"נבדקו {total} אובייקטים — מסד הנתונים שלם");
    }

    // ── helpers ───────────────────────────────────────────────────────────

    private static readonly Regex CreateObject = new(
        @"CREATE\s+(?:OR\s+ALTER\s+)?(TABLE|VIEW|PROCEDURE|PROC|FUNCTION)\s+(?:\[?dbo\]?\.)?\[?(\w+)\]?",
        RegexOptions.IgnoreCase);

    public static List<(string Type, string Name)> ObjectsCreatedBy(string sql) =>
        CreateObject.Matches(sql)
            .Select(m => (Type: NormalizeType(m.Groups[1].Value), Name: m.Groups[2].Value))
            .Where(o => !o.Name.StartsWith("#"))
            .Distinct()
            .ToList();

    private static string NormalizeType(string t) => t.ToUpperInvariant() switch
    {
        "PROC" => "PROCEDURE",
        var x => x,
    };

    private static bool ObjectExists(SqlConnection conn, string type, string name)
    {
        string types = type.ToUpperInvariant() switch
        {
            "TABLE" => "'U'",
            "VIEW" => "'V'",
            "PROCEDURE" => "'P'",
            "FUNCTION" => "'FN','IF','TF'",
            _ => "'U','V','P','FN','IF','TF'",
        };
        using var cmd = new SqlCommand(
            $"SELECT COUNT(*) FROM sys.objects WHERE name = @n AND SCHEMA_NAME(schema_id) = 'dbo' AND type IN ({types})", conn);
        cmd.Parameters.AddWithValue("@n", name);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    // No user = the Windows login (a server set to Windows authentication only).
    private static string Cs(string server, string database, string user, string password) =>
        string.IsNullOrWhiteSpace(user)
            ? $"Server={server};Database={database};Integrated Security=True;" +
              "Encrypt=False;Trust Server Certificate=True;Connect Timeout=30"
            : $"Server={server};Database={database};User Id={user};Password={password};" +
              "Encrypt=False;Trust Server Certificate=True;Connect Timeout=30";
}
