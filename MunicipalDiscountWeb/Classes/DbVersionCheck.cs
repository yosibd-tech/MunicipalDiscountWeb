using System.Reflection;
using Microsoft.Data.SqlClient;

namespace MunicipalDiscountWeb.Classes;

/// <summary>
/// Checks — never changes — the shared database at startup. It is built and
/// upgraded only by the installer from the numbered scripts, which record every
/// applied script in tbDbSchemaVersions. This build knows the last script it was
/// built with (RequiredDbScript, from build_install_package.ps1); a development
/// build has none and only checks that the database was installed at all.
/// Same rules as the desktop apps' DbVersionCheck. The installer restarts the
/// service after every upgrade, so one check at startup is enough.
/// </summary>
public static class DbVersionCheck
{
    /// <summary>Null = OK; otherwise the reason every page shows instead.</summary>
    public static string? BlockingProblem { get; private set; }

    /// <summary>A newer database than this build — logged, the site keeps working.</summary>
    public static string? Warning { get; private set; }

    private static string? RequiredScript =>
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "RequiredDbScript" && !string.IsNullOrWhiteSpace(a.Value))?.Value;

    public static void Run()
    {
        try
        {
            var applied = new List<string>();
            using (var conn = new SqlConnection(DatabaseConfig.ConnectionString))
            {
                conn.Open();
                using var exists = new SqlCommand("SELECT OBJECT_ID('dbo.tbDbSchemaVersions', 'U')", conn);
                if (exists.ExecuteScalar() is not DBNull and not null)
                {
                    using var cmd = new SqlCommand("SELECT ScriptName FROM dbo.tbDbSchemaVersions", conn);
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read()) applied.Add(rd.GetString(0));
                }
            }

            if (applied.Count == 0)
            {
                BlockingProblem = "מסד הנתונים לא הותקן על ידי תוכנת ההתקנה. יש להריץ את תוכנת ההתקנה.";
                return;
            }

            string? required = RequiredScript;
            if (required == null) return;

            if (!applied.Contains(required, StringComparer.OrdinalIgnoreCase))
            {
                BlockingProblem = $"מסד הנתונים ישן מגרסת האתר (חסר העדכון {required}). יש להריץ את תוכנת ההתקנה.";
                return;
            }

            string newest = applied.OrderByDescending(Number).First();
            if (Number(newest) > Number(required))
                Warning = $"מסד הנתונים חדש מגרסת האתר המותקנת (מסד: {newest}, אתר: {required}).";
        }
        catch (Exception ex)
        {
            BlockingProblem = "לא ניתן להתחבר למסד הנתונים: " + ex.Message;
        }
    }

    private static int Number(string script) =>
        int.TryParse(new string(script.TakeWhile(char.IsDigit).ToArray()), out int n) ? n : 0;
}
