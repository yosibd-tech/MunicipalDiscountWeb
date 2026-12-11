using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using MunicipalDiscountWeb.Classes;

namespace MunicipalDiscountWeb.Setup;

/// <summary>
/// The install itself, one step at a time, with nothing of the UI in it: the
/// form hands over an <see cref="InstallOptions"/> and receives progress lines.
///
/// Every step is written so it can run a second time on a machine that is
/// already installed — folders are created only when missing, the service is
/// reconfigured rather than duplicated, the firewall rule is replaced. An
/// install that cannot be repeated is one nobody dares to fix.
/// </summary>
public class Installer
{
    private readonly Action<string> _log;
    private readonly Action<string> _step;

    public Installer(Action<string> log, Action<string> step)
    {
        _log = log;
        _step = step;
    }

    public void Run(InstallOptions o)
    {
        CheckRuntime(o);

        // Read before the settings file is replaced, and decrypt here: from this
        // point on the install behaves as if the password had been typed.
        if (o.UseExistingPassword)
        {
            o.SqlPassword = ReadExistingPassword(o.TargetFolder);
            _log("הסיסמה נלקחה מקובץ ההגדרות הקיים");
        }

        // The form asks to close them first; this is the guard for the copy
        // (a locked exe fails it halfway) and for the database scripts.
        var running = RunningApps();
        if (running.Count > 0)
            throw new InvalidOperationException(
                "יש לסגור את האפליקציות הפתוחות ולהריץ שוב:\n  " + string.Join("\n  ", running));

        bool full = !o.UpdateOnly;
        if (o.UpdateOnly)
            _log("עדכון גרסה: קבצים ומסד נתונים בלבד — ההגדרות, התיקיות והמשימות נשארות כמו שהן");

        StopService(o.ServiceName);
        CopyApplication(o);
        if (full) CreateRegistryFolder(o);
        if (full) WriteAppSettings(o); else RestoreAppSettings(o.TargetFolder);
        MigrateDatabase(o);
        TestDatabase(o);
        WriteSiteAddress(o);
        if (full)
        {
            try { SqlServerMemory.Configure(ConnectionString(o), _log); }
            catch (Exception ex) { _log($"שים לב: הגדרת הזיכרון של SQL Server לא בוצעה ({ex.Message})"); }
            WriteParameters(o);
            SetWorkFolders(o);
        }
        InstallService(o);
        if (full) OpenFirewallPort(o);
        StartService(o.ServiceName);
        VerifySite(o);
        // Every run - an update too - writes the site shortcut afresh, with
        // this machine's address (user, 2026-12-11).
        CreateWebShortcuts(o);

        if (o.InstallDesktop) InstallDesktopApp(o);
        if (o.InstallYbd) InstallYbdApp(o);
        if (full && o.InstallYbd && o.CreateYbdTasks) CreateYbdTasks(o);
        CreateWorkFolders(o);
        InstallLicenseHandler(o);

        RecordInstalledVersion(o);

        _step(o.UpdateOnly ? "העדכון הושלם" : "ההתקנה הושלמה");
        _log("");
        _log($"כתובת לעובדים:  {SiteAddress(o)}");
        _log($"קיצור דרך לעובדים:  {WorkerShortcutPath(o)}");
        _log($"טביעת האצבע של השרת (לרישיון):  {GoSupport.Licensing.LicenseService.CurrentFingerprint}");
    }

    // ── the GoSupport license ─────────────────────────────────────────────

    /// <summary>
    /// Where GoSupportLicense.exe lives. Under Program Files, never ProgramData:
    /// the exe runs elevated (it writes HKLM), so ordinary users must not be
    /// able to replace it.
    /// </summary>
    public static readonly string LicenseHandlerFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GoSupport", "License");

    public const string LicenseHandlerExe = "GoSupportLicense.exe";

    /// <summary>
    /// In a full install and in an update: copies the license handler, prepares
    /// the machine-wide license storage (ProgramData folder + HKLM key that the
    /// apps, run as ordinary users, may update), and registers the .golic file
    /// association, so the emailed license file installs with a double-click.
    /// Failures are reported, not thrown: the apps are installed by now, and a
    /// license can still be installed later from the installer's button.
    /// </summary>
    private void InstallLicenseHandler(InstallOptions o)
    {
        _step("רישיון — כלי התקנת הרישיון");

        try
        {
            GoSupport.Licensing.LicenseService.PrepareStorage();
            _log("אחסון הרישיון הוכן (ProgramData + רישום)");
        }
        catch (Exception ex) { _log($"שים לב: הכנת אחסון הרישיון נכשלה ({ex.Message})"); }

        if (!File.Exists(Path.Combine(o.LicenseSourceFolder, LicenseHandlerExe)))
        {
            _log($"שים לב: בחבילה אין {LicenseHandlerExe} (תיקיית license) — הקישור לקובצי .golic לא נרשם");
            return;
        }

        try
        {
            int copied = CopyFolder(o.LicenseSourceFolder, LicenseHandlerFolder);
            _log($"הועתקו {copied} קבצים אל {LicenseHandlerFolder}");
        }
        catch (Exception ex)
        {
            _log($"שים לב: כלי הרישיון לא הועתק ({ex.Message.Trim()})");
            return;
        }

        try
        {
            string exe = Path.Combine(LicenseHandlerFolder, LicenseHandlerExe);
            using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine,
                                                                      Microsoft.Win32.RegistryView.Registry64);
            using (var ext = hklm.CreateSubKey(@"SOFTWARE\Classes" + GoSupport.Licensing.LicenseConstants.FileExtension, true))
                ext.SetValue("", "GoSupport.License");
            using (var type = hklm.CreateSubKey(@"SOFTWARE\Classes\GoSupport.License", true))
            {
                type.SetValue("", "קובץ רישיון");
                using (var icon = type.CreateSubKey("DefaultIcon", true)) icon.SetValue("", $"\"{exe}\",0");
                using (var cmd = type.CreateSubKey(@"shell\open\command", true)) cmd.SetValue("", $"\"{exe}\" \"%1\"");
            }
            _log("קובצי .golic נפתחים בלחיצה כפולה בכלי התקנת הרישיון");
        }
        catch (Exception ex) { _log($"שים לב: רישום הקישור לקובצי .golic נכשל ({ex.Message})"); }
    }

    // One shortcut for the clerks and the phone-call workers: the site opens
    // each user's own page (user, 2026-11-27).
    public const string WebShortcutName = "גביה והנחות";

    /// <summary>
    /// Earlier names, removed beside the new one: "בדיקת זכאות להנחה" until
    /// 2026-11-27, then "מבחן הכנסה" - which no longer fit once the site also
    /// held the phone-call page.
    /// </summary>
    private static readonly string[] OldWebShortcutNames = { "בדיקת זכאות להנחה", "מבחן הכנסה" };

    /// <summary>
    /// By machine name, not localhost: the same address has to work from a
    /// worker's browser, and the shortcut file is copied to them as it is.
    /// </summary>
    public static string SiteAddress(InstallOptions o) =>
        $"http://{Environment.MachineName}:{o.Port}/";

    /// <summary>Beside the install folder, not inside it — a reinstall replaces the app folder's files.</summary>
    public static string WorkerShortcutPath(InstallOptions o) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.TargetFolder).TrimEnd('\\'))
                     ?? o.TargetFolder,
                     WebShortcutName + ".url");

    // ── 1. runtime ────────────────────────────────────────────────────────

    /// <summary>
    /// The published apps are framework-dependent: the web app needs the
    /// ASP.NET Core runtime, the desktop app the Windows Desktop runtime.
    /// Checked first: without them the service registers happily and then
    /// refuses to start, which is a far more confusing failure.
    ///
    /// On a clean machine there may be no dotnet.exe at all - that is the
    /// same answer as "not installed", not a crash.
    /// </summary>
    private void CheckRuntime(InstallOptions o)
    {
        _step("בדיקת דרישות");

        string output;
        try
        {
            (_, output) = Run("dotnet", "--list-runtimes");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            output = "";
        }

        var missing = new List<string>();

        if (!output.Contains("Microsoft.AspNetCore.App 8."))
            missing.Add("ASP.NET Core Runtime 8");

        bool needsDesktopRuntime = o.InstallDesktop || o.InstallYbd;

        if (needsDesktopRuntime && !output.Contains("Microsoft.WindowsDesktop.App 8."))
            missing.Add(".NET Desktop Runtime 8 (לאפליקציות שולחן העבודה)");

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "חסר במחשב זה:\n  " + string.Join("\n  ", missing) + "\n\n" +
                "להורדה: https://dotnet.microsoft.com/download/dotnet/8.0\n" +
                "(ASP.NET Core Runtime — Hosting Bundle; .NET Desktop Runtime — x64)\n" +
                "יש להתקין ולהריץ את ההתקנה שוב.");
        }

        _log("ASP.NET Core Runtime 8 — נמצא");
        if (needsDesktopRuntime) _log(".NET Desktop Runtime 8 — נמצא");
    }

    /// <summary>
    /// The password out of an appsettings.json already on this machine. DPAPI is
    /// machine-bound, so a file copied from elsewhere cannot be read here - and
    /// that is exactly what this reports.
    /// </summary>
    public static string ReadExistingPassword(string folder)
    {
        string path = Path.Combine(folder, "appsettings.json");

        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"לא נמצא קובץ הגדרות קיים:\n{path}\n\nיש להזין סיסמה.");
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));

        if (!doc.RootElement.TryGetProperty("ConnectionString", out var section) ||
            !section.TryGetProperty("EncryptedPassword", out var encrypted) ||
            string.IsNullOrWhiteSpace(encrypted.GetString()))
        {
            throw new InvalidOperationException(
                "בקובץ ההגדרות הקיים אין סיסמה שמורה. יש להזין סיסמה.");
        }

        try
        {
            return SecretProtector.Decrypt(encrypted.GetString()!);
        }
        catch (Exception)
        {
            throw new InvalidOperationException(
                "הסיסמה השמורה הוצפנה במחשב אחר ולא ניתן לקרוא אותה כאן.\n" +
                "יש להזין את הסיסמה.");
        }
    }

    // ── an installation already here ──────────────────────────────────────

    /// <summary>
    /// The desktop apps open right now, in any user's session, by the names
    /// shown to the operator. An open app locks its files (the copy fails
    /// halfway) and should not be using the database while scripts run. A
    /// scheduled run of MonicipalYBD counts too - it ends by itself.
    /// </summary>
    public static List<string> RunningApps()
    {
        var running = new List<string>();
        foreach (var (process, shown) in new[]
                 {
                     ("MunicipalDiscount", "ניהול הנחות (MunicipalDiscount)"),
                     ("MonicipalYBD", "ניהול גביית ארנונה (MonicipalYBD) — או משימה מתוזמנת שרצה כעת"),
                 })
        {
            var found = Process.GetProcessesByName(process);
            if (found.Length > 0) running.Add(shown);
            foreach (var p in found) p.Dispose();
        }
        return running;
    }

    /// <summary>What an earlier install left in its settings file.</summary>
    public sealed record ExistingInstall(string Server, string Database, string User, int Port);

    /// <summary>
    /// The installation in <paramref name="folder"/>, when there is one whose
    /// stored password can be read on this machine - only then can an update
    /// run without asking for anything. Null otherwise.
    /// </summary>
    public static ExistingInstall? FindExisting(string folder)
    {
        try
        {
            string path = Path.Combine(folder, "appsettings.json");
            if (!File.Exists(path)) return null;
            ReadExistingPassword(folder);   // throws when it cannot be read here

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var cs = doc.RootElement.GetProperty("ConnectionString");
            string Get(string name) =>
                cs.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

            int port = 5000;
            if (doc.RootElement.TryGetProperty("Urls", out var urls))
            {
                string u = urls.GetString() ?? "";
                if (int.TryParse(u[(u.LastIndexOf(':') + 1)..].TrimEnd('/'), out int p)) port = p;
            }

            string server = Get("Server"), database = Get("Database"), user = Get("User");
            if (server.Length == 0 || database.Length == 0 || user.Length == 0) return null;
            return new ExistingInstall(server, database, user, port);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Update only: the package's own appsettings.json has just been copied
    /// over the working one, which CopyApplication kept as .bak - put it back,
    /// exactly as it was.
    /// </summary>
    private void RestoreAppSettings(string folder)
    {
        _step("שמירת קובץ ההגדרות הקיים");

        string settings = Path.Combine(folder, "appsettings.json");
        string kept = settings + ".bak";
        if (File.Exists(kept))
        {
            File.Copy(kept, settings, overwrite: true);
            _log("קובץ ההגדרות הקיים הוחזר למקומו — לא שונה דבר");
        }
        else
        {
            _log("קובץ ההגדרות לא הוחלף");
        }
    }

    // ── 2. the application files ──────────────────────────────────────────

    private void CopyApplication(InstallOptions o)
    {
        _step("העתקת קבצי האפליקציה");

        if (!Directory.Exists(o.SourceFolder))
            throw new InvalidOperationException($"תיקיית המקור לא נמצאה:\n{o.SourceFolder}");

        string exe = Path.Combine(o.SourceFolder, "MunicipalDiscountWeb.exe");
        if (!File.Exists(exe))
        {
            throw new InvalidOperationException(
                "בתיקיית המקור אין MunicipalDiscountWeb.exe.\n" +
                "יש לבחור את התיקייה שנוצרה על ידי dotnet publish.");
        }

        if (SameFolder(o.SourceFolder, o.TargetFolder))
        {
            _log("המקור והיעד זהים — לא הועתק דבר");
            return;
        }

        // Kept before the copy, not after: the published folder carries its own
        // appsettings.json, and once it lands here the working one is gone.
        string settings = Path.Combine(o.TargetFolder, "appsettings.json");
        if (File.Exists(settings))
        {
            File.Copy(settings, settings + ".bak", overwrite: true);
            _log("קובץ ההגדרות הקודם נשמר כ-appsettings.json.bak");
        }

        int copied = CopyFolder(o.SourceFolder, o.TargetFolder);
        _log($"הועתקו {copied} קבצים אל {o.TargetFolder}");
    }

    /// <summary>
    /// Publishing straight into the install folder is normal, and then there is
    /// nothing to copy. Copying a file onto itself fails with "used by another
    /// process", which says nothing about what actually happened.
    /// </summary>
    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'),
                      Path.GetFullPath(b).TrimEnd('\\'),
                      StringComparison.OrdinalIgnoreCase);

    private static int CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        int copied = 0;

        foreach (string file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
            copied++;
        }

        foreach (string dir in Directory.GetDirectories(source))
            copied += CopyFolder(dir, Path.Combine(target, Path.GetFileName(dir)));

        return copied;
    }

    // ── 3. the protected folder for the registry workbook ─────────────────

    /// <summary>
    /// Creates the folder the population-registry workbook lives in and takes
    /// away inherited access: this is מרשם אוכלוסין data, and "everyone who can
    /// read C:\" is not who should be able to open it.
    ///
    /// Left with access: SYSTEM (the service runs as it and must read the file)
    /// and the administrators. One further account may be named — the person who
    /// replaces the file each time a new export arrives — and gets read only.
    /// </summary>
    private void CreateRegistryFolder(InstallOptions o)
    {
        _step("יצירת תיקייה מאובטחת לקובץ רישום אוכלוסין");

        bool existed = Directory.Exists(o.RegistryFolder);
        Directory.CreateDirectory(o.RegistryFolder);
        _log(existed ? $"התיקייה קיימת: {o.RegistryFolder}" : $"נוצרה תיקייה: {o.RegistryFolder}");

        var info = new DirectoryInfo(o.RegistryFolder);
        var acl = info.GetAccessControl();

        // Inherited permissions are dropped rather than copied — copying them
        // would keep exactly the access this folder is meant not to have.
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        foreach (FileSystemAccessRule existing in
                 acl.GetAccessRules(true, false, typeof(SecurityIdentifier)))
        {
            acl.RemoveAccessRule(existing);
        }

        AddRule(acl, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl);
        AddRule(acl, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl);

        if (!string.IsNullOrWhiteSpace(o.RegistryReaderAccount))
        {
            try
            {
                var account = new NTAccount(o.RegistryReaderAccount.Trim());
                account.Translate(typeof(SecurityIdentifier));   // fails early if unknown
                AddRule(acl, account, FileSystemRights.ReadAndExecute);
                _log($"הורשאת קריאה: {o.RegistryReaderAccount}");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"לא נמצא חשבון בשם '{o.RegistryReaderAccount}':\n{ex.Message}\n\n" +
                    "יש להזין שם משתמש קיים (למשל MACHINE\\User) או להשאיר ריק.");
            }
        }

        // The account that replaces the file every month (IT). On the folder
        // itself: list, read, create files, delete files - but not delete the
        // folder or change its permissions. On the files in it: Modify, so a
        // copy over the old file ("Replace") works.
        if (!string.IsNullOrWhiteSpace(o.RegistryWriterAccount))
        {
            try
            {
                var writer = new NTAccount(o.RegistryWriterAccount.Trim());
                writer.Translate(typeof(SecurityIdentifier));   // fails early if unknown
                acl.AddAccessRule(new FileSystemAccessRule(
                    writer,
                    FileSystemRights.ReadAndExecute | FileSystemRights.Write |
                    FileSystemRights.DeleteSubdirectoriesAndFiles,
                    InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
                acl.AddAccessRule(new FileSystemAccessRule(
                    writer, FileSystemRights.Modify,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.InheritOnly, AccessControlType.Allow));
                _log($"הורשאת עדכון הקובץ: {o.RegistryWriterAccount}");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"לא נמצא חשבון בשם '{o.RegistryWriterAccount}':\n{ex.Message}\n\n" +
                    "יש להזין שם משתמש או קבוצה קיימים (למשל DOMAIN\\IT-Registry) או להשאיר ריק.");
            }
        }

        info.SetAccessControl(acl);
        _log("הורשאות הוגדרו: SYSTEM ומנהלים" +
             (string.IsNullOrWhiteSpace(o.RegistryReaderAccount) ? "" : ", קריאה לחשבון הנוסף") +
             (string.IsNullOrWhiteSpace(o.RegistryWriterAccount) ? "" : ", עדכון לחשבון המחשוב"));

        string workbook = Path.Combine(o.RegistryFolder, o.RegistryFileName);
        _log(File.Exists(workbook)
            ? $"הקובץ נמצא: {workbook}"
            : $"שים לב: הקובץ {o.RegistryFileName} עדיין אינו בתיקייה — יש להעתיקו לשם.");
    }

    private static void AddRule(DirectorySecurity acl, IdentityReference who, FileSystemRights rights)
    {
        acl.AddAccessRule(new FileSystemAccessRule(
            who, rights,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
    }

    // ── 4. appsettings.json ───────────────────────────────────────────────

    /// <summary>
    /// Writes the settings file next to the published app, with the password
    /// encrypted HERE — DPAPI at LocalMachine scope, so the value only ever
    /// works on this machine, which is the whole point of it.
    ///
    /// The previous working file was kept as appsettings.json.bak by
    /// CopyApplication, so a mistyped server name is not the end of an install.
    /// </summary>
    private void WriteAppSettings(InstallOptions o)
    {
        _step("כתיבת קובץ ההגדרות");

        string path = Path.Combine(o.TargetFolder, "appsettings.json");

        var settings = new JsonObject
        {
            ["Urls"] = $"http://0.0.0.0:{o.Port}",
            ["ConnectionString"] = new JsonObject
            {
                ["Server"] = o.SqlServer,
                ["Database"] = o.SqlDatabase,
                ["User"] = o.SqlUser,
                ["EncryptedPassword"] = SecretProtector.Encrypt(o.SqlPassword),
                ["AdditionalOptions"] = "Encrypt=False;Trust Server Certificate=True",
            },
            ["FamilyRegistry"] = new JsonObject
            {
                ["Directory"] = o.RegistryFolder,
                ["FileNamePattern"] = o.RegistryFileName,
                ["AdultAge"] = 18,
            },
            ["Logging"] = new JsonObject
            {
                ["LogLevel"] = new JsonObject
                {
                    ["Default"] = "Information",
                    ["Microsoft.AspNetCore"] = "Warning",
                },
            },
            ["AllowedHosts"] = "*",
        };

        File.WriteAllText(path,
            settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        _log($"נכתב: {path}");
        _log("הסיסמה הוצפנה עבור מחשב זה בלבד");
    }

    // ── 5. the database ───────────────────────────────────────────────────

    /// <summary>
    /// Creates the database when missing, runs the scripts it hasn't had yet,
    /// and verifies it is complete (DatabaseMigrator). No backup to restore.
    /// </summary>
    private void MigrateDatabase(InstallOptions o)
    {
        _step("יצירה / עדכון של מסד הנתונים");

        DatabaseMigrator.Result r;
        try
        {
            r = new DatabaseMigrator(_log).Run(o.SqlServer, o.SqlDatabase, o.SqlUser, o.SqlPassword,
                                               o.MigrationsFolder, PackageVersion);
        }
        catch (SqlException ex)
        {
            throw new InvalidOperationException(ExplainSqlError(ex, o.SqlServer, o.SqlDatabase));
        }

        if (r.Created)
            _log("מסד נתונים חדש נבנה במלואו: מבנה + נתוני פתיחה. בכניסה הראשונה: admin / admin");
    }

    private void TestDatabase(InstallOptions o)
    {
        _step("בדיקת חיבור למסד הנתונים");

        int users;
        try
        {
            users = CountUsers(ConnectionString(o));
        }
        catch (SqlException ex)
        {
            throw new InvalidOperationException(ExplainSqlError(ex, o.SqlServer, o.SqlDatabase));
        }

        _log($"החיבור הצליח — {users} משתמשים בטבלת tbUsers");
    }

    /// <summary>Opens the database and counts tbUsers. Nothing is written.</summary>
    public static int CountUsers(string connectionString)
    {
        using var conn = new SqlConnection(connectionString);
        conn.Open();

        using var cmd = new SqlCommand("SELECT COUNT(*) FROM tbUsers", conn);
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    /// <summary>
    /// The SQL Server errors a fresh machine actually produces, each with what
    /// to do about it. The raw English message stays at the bottom for whoever
    /// has to dig further.
    /// </summary>
    public static string ExplainSqlError(SqlException ex, string server, string database)
    {
        string advice = ex.Number switch
        {
            4060 =>
                $"מסד הנתונים '{database}' לא קיים בשרת {server}.\n" +
                "ההתקנה תיצור אותו בעצמה — אין צורך בגיבוי.",
            18456 =>
                "הכניסה נדחתה: שם המשתמש או הסיסמה שגויים,\n" +
                "או שהשרת מאפשר כניסת Windows בלבד.\n" +
                "ב-SSMS: מאפייני השרת → Security → SQL Server and Windows Authentication mode,\n" +
                "להפעיל את המשתמש (Logins → sa → Status → Enabled), ולהפעיל מחדש את שירות SQL Server.",
            208 =>
                $"המסד '{database}' קיים אך חסרה בו טבלה. ההתקנה בונה ומשלימה את המבנה — יש להריץ אותה.",
            2 or 53 or -1 or 26 or 40 =>
                $"השרת '{server}' לא נמצא או אינו עונה.\n" +
                "יש לבדוק ששירות SQL Server פועל ושם השרת נכון\n" +
                "(מופע ברירת מחדל = שם המחשב בלבד; מופע בשם = מחשב\\מופע).",
            _ => "החיבור למסד הנתונים נכשל.",
        };

        return $"{advice}\n\n({ex.Number}) {ex.Message}";
    }

    // ── the package version ───────────────────────────────────────────────

    /// <summary>
    /// The package version (YYYY.M.N) — build_install_package.ps1 -Version
    /// publishes the installer and all three apps with the same number. Null
    /// for a plain build (1.0.0), which installs as a development build.
    /// </summary>
    public static string? PackageVersion
    {
        get
        {
            var v = typeof(Installer).Assembly.GetName().Version;
            if (v == null || (v.Major == 1 && v.Minor == 0 && v.Build == 0)) return null;
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static string PackageVersionDisplay =>
        PackageVersion == null ? "גרסת פיתוח" : $"גרסה {PackageVersion}";

    /// <summary>
    /// Records which package this database was last installed with, so a
    /// municipality's version can be seen without opening the apps (it shows
    /// in MonicipalYBD's "פרמטרים" too). Upserted, so a re-install updates it.
    /// A development build records nothing.
    /// </summary>
    private void RecordInstalledVersion(InstallOptions o)
    {
        _step("רישום גרסת ההתקנה במסד הנתונים");

        if (PackageVersion == null)
        {
            _log("גרסת פיתוח — לא נרשמה גרסה");
            return;
        }

        try
        {
            using var conn = new SqlConnection(ConnectionString(o));
            conn.Open();
            SetAppSetting(conn, "InstalledVersion", PackageVersion, "גרסת החבילה שהותקנה לאחרונה");
            SetAppSetting(conn, "InstalledDate", DateTime.Now.ToString("dd/MM/yyyy HH:mm"), "מועד ההתקנה האחרונה");
            _log($"נרשמה גרסה {PackageVersion}");
        }
        catch (SqlException ex)
        {
            // tbGAppSettings is created by MonicipalYBD; on a database it has
            // never opened the row can't be written yet. Not a failed install.
            _log($"שים לב: הגרסה לא נרשמה במסד הנתונים ({ex.Message})");
        }
    }

    private static void SetAppSetting(SqlConnection conn, string key, string value, string description)
    {
        const string sql = @"
            UPDATE tbGAppSettings
            SET    [Value] = @value
            WHERE  [Key]   = @key;

            INSERT INTO tbGAppSettings ([Key], [Value], [Description], [ParametersGroup])
            SELECT @key, @value, @description, N'הגדרות שונות'
            WHERE  NOT EXISTS (SELECT 1 FROM tbGAppSettings WHERE [Key] = @key);";

        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@value", value);
        cmd.Parameters.AddWithValue("@description", description);
        cmd.ExecuteNonQuery();
    }

    private static string ConnectionString(InstallOptions o) =>
        ConnectionStringFor(o.SqlServer, o.SqlDatabase, o.SqlUser, o.SqlPassword);

    public static string ConnectionStringFor(string server, string database, string user, string password) =>
        $"Server={server};Database={database};User Id={user};" +
        $"Password={password};Encrypt=False;Trust Server Certificate=True";

    /// <summary>
    /// User "admin" / password "admin", active and admin — created when
    /// missing. The apps no longer create a default user themselves (the
    /// database comes from the installer's scripts), so this is the way back
    /// in when nobody can log in. Returns true when the user was created.
    /// </summary>
    public static bool ResetAdmin(string connectionString)
    {
        const string sql = @"
            IF EXISTS (SELECT 1 FROM tbUsers WHERE Username = N'admin')
            BEGIN
                UPDATE tbUsers SET Password = N'admin', IsAdmin = 1, IsActive = 1 WHERE Username = N'admin';
                SELECT 0;
            END
            ELSE
            BEGIN
                INSERT INTO tbUsers (Username, Password, FullName, IdentityCard, IsAdmin, IsActive)
                VALUES (N'admin', N'admin', N'מנהל מערכת', N'000000000', 1, 1);
                SELECT 1;
            END";
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        using var cmd = new SqlCommand(sql, conn);
        return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
    }

    /// <summary>
    /// Records the registry folder in tbMainParameters, which is what the app
    /// actually reads — appsettings is only its fallback. Written as an update
    /// or an insert, so an install run twice does not double the rows.
    /// </summary>
    private void WriteParameters(InstallOptions o)
    {
        _step("עדכון פרמטרים במסד הנתונים");

        using var conn = new SqlConnection(ConnectionString(o));
        conn.Open();

        SetParameter(conn, "FamilyRegistryDir", o.RegistryFolder,
            "תיקיית קובץ רישום אוכלוסין");
        SetParameter(conn, "FamilyRegistryFile", o.RegistryFileName,
            "שם קובץ רישום אוכלוסין");

        _log("נכתבו FamilyRegistryDir ו-FamilyRegistryFile");
    }

    /// <summary>
    /// The site's address, for the discounts app: its "בדיקת זכאות להנחה" button
    /// opens the eligibility page in the browser (the desktop form was removed,
    /// 2026-11-27). Written in an update too - it follows from this machine's
    /// name and the port, both known then, and an older install has no row.
    /// </summary>
    private void WriteSiteAddress(InstallOptions o)
    {
        using var conn = new SqlConnection(ConnectionString(o));
        conn.Open();
        SetParameter(conn, "WebSiteUrl", SiteAddress(o),
            "כתובת האתר — כפתור \"בדיקת זכאות להנחה\" פותח אותה בדפדפן");
        _log($"WebSiteUrl = {SiteAddress(o)}");
    }

    // The folders the manager works with every day, per app: the system root
    // they ship under (the database scripts' defaults) and the subfolders that
    // move to the manager's profile. Logs, config, backups, the phone-call
    // pages, the apps and the population registry stay where they are - SQL
    // Server, IIS and the protected registry folder rely on those.
    private static readonly (string Table, string SystemRoot, string WorkName, string[] Moved)[] WorkFolderSets =
    {
        // HelperFiles: the collection app's helper folders moved out of Import (0019, 2026-11-28).
        ("tbGAppSettings",   @"C:\MonicipalYBD",      "MonicipalYBD",      new[] { "Import", "Reports", "LegalProceedings", "HelperFiles" }),
        ("tbMainParameters", @"C:\MunicipalDiscount", "MunicipalDiscount", new[] { "Import", "Reports", "HelperFiles" }),
    };

    /// <summary>The collection app's work folder in the manager's profile.</summary>
    public static string YbdWorkRoot(InstallOptions o) =>
        Path.Combine(o.ManagerProfileFolder, "MonicipalYBD");

    /// <summary>
    /// Points the import / report / legal folder settings of both apps at the
    /// manager's profile (C:\Users\name\MonicipalYBD\Import\..., and so on).
    /// Only rows still under the shipped root are changed, so a folder someone
    /// set by hand is left alone and a second run changes nothing. The apps
    /// create the folders, with their Hebrew names, when the manager opens them.
    /// Files already in the old folders are not moved.
    /// </summary>
    private void SetWorkFolders(InstallOptions o)
    {
        _step("תיקיות העבודה של המנהל");

        const string sql = @"
            UPDATE {0}
            SET    [Value] = @to + SUBSTRING([Value], LEN(@from) + 1, 4000)
            WHERE  [Value] = @from OR LEFT([Value], LEN(@from) + 1) = @from + N'\';";

        using var conn = new SqlConnection(ConnectionString(o));
        conn.Open();

        foreach (var (table, systemRoot, workName, moved) in WorkFolderSets)
        {
            string workRoot = Path.Combine(o.ManagerProfileFolder, workName);
            Directory.CreateDirectory(workRoot);
            int rows = 0;
            foreach (string sub in moved)
            {
                using var cmd = new SqlCommand(string.Format(sql, table), conn);
                cmd.Parameters.AddWithValue("@from", Path.Combine(systemRoot, sub));
                cmd.Parameters.AddWithValue("@to", Path.Combine(workRoot, sub));
                rows += cmd.ExecuteNonQuery();
            }
            _log($"{workRoot}: {rows} תיקיות ({string.Join(", ", moved)})");
        }
    }

    private static void SetParameter(SqlConnection conn, string key, string value, string description)
    {
        const string sql = @"
            UPDATE tbMainParameters
            SET    [Value] = @value
            WHERE  [Key]   = @key;

            INSERT INTO tbMainParameters ([Key], [Value], [Description])
            SELECT @key, @value, @description
            WHERE  NOT EXISTS (SELECT 1 FROM tbMainParameters WHERE [Key] = @key);";

        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@value", value);
        cmd.Parameters.AddWithValue("@description", description);
        cmd.ExecuteNonQuery();
    }

    // ── 6. the service ────────────────────────────────────────────────────

    private void StopService(string name)
    {
        var (exists, _) = Run("sc.exe", $"query \"{name}\"");
        if (!exists) return;

        _step("עצירת השירות הקיים");
        Run("sc.exe", $"stop \"{name}\"");

        // The file copy that follows fails while the exe is still running, and
        // a service does not stop the instant it is asked to.
        for (int i = 0; i < 20; i++)
        {
            var (_, state) = Run("sc.exe", $"query \"{name}\"");
            if (state.Contains("STOPPED")) break;
            Thread.Sleep(500);
        }

        _log("השירות נעצר");
    }

    /// <summary>
    /// Registers the service, or points an existing one at the new folder. The
    /// service runs as LocalSystem: the registry workbook is on this machine,
    /// so there is no network hop and no account password to keep alive.
    /// </summary>
    private void InstallService(InstallOptions o)
    {
        _step("התקנת השירות");

        string exe = Path.Combine(o.TargetFolder, "MunicipalDiscountWeb.exe");
        var (exists, _) = Run("sc.exe", $"query \"{o.ServiceName}\"");

        if (exists)
        {
            Require("sc.exe", $"config \"{o.ServiceName}\" binPath= \"{exe}\" start= auto obj= LocalSystem");
            _log("השירות הקיים עודכן");
        }
        else
        {
            Require("sc.exe",
                $"create \"{o.ServiceName}\" binPath= \"{exe}\" start= auto obj= LocalSystem " +
                $"DisplayName= \"Municipal Discount Web\"");
            Run("sc.exe", $"description \"{o.ServiceName}\" \"טופס בדיקת זכאות להנחה - גרסת web\"");
            _log("השירות נוצר");
        }
    }

    private void StartService(string name)
    {
        _step("הפעלת השירות");
        Require("sc.exe", $"start \"{name}\"");

        for (int i = 0; i < 20; i++)
        {
            var (_, state) = Run("sc.exe", $"query \"{name}\"");
            if (state.Contains("RUNNING"))
            {
                _log("השירות פועל");
                return;
            }

            Thread.Sleep(500);
        }

        throw new InvalidOperationException(
            "השירות נרשם אך אינו עולה.\n" +
            "יש לבדוק ב-Event Viewer → Windows Logs → Application.");
    }

    // ── 7. firewall ───────────────────────────────────────────────────────

    /// <summary>
    /// Without this the site answers on the manager's machine and nowhere else.
    /// The rule is deleted first, so a second install does not leave two of them.
    /// </summary>
    private void OpenFirewallPort(InstallOptions o)
    {
        _step("פתיחת הפורט בחומת האש");

        string rule = $"MunicipalDiscountWeb {o.Port}";
        Run("netsh", $"advfirewall firewall delete rule name=\"{rule}\"");
        Require("netsh",
            $"advfirewall firewall add rule name=\"{rule}\" dir=in action=allow " +
            $"protocol=TCP localport={o.Port}");

        _log($"פורט {o.Port} פתוח לכניסה");
    }

    // ── 8. does it actually answer? ───────────────────────────────────────

    private void VerifySite(InstallOptions o)
    {
        _step("בדיקת האתר");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                var response = http.GetAsync($"http://localhost:{o.Port}/").GetAwaiter().GetResult();
                _log($"האתר עונה (HTTP {(int)response.StatusCode})");
                return;
            }
            catch (Exception) when (attempt < 5)
            {
                Thread.Sleep(2000);    // the service is still coming up
            }
        }

        throw new InvalidOperationException(
            $"השירות פועל אך האתר אינו עונה על פורט {o.Port}.\n" +
            "יש לבדוק ב-Event Viewer → Windows Logs → Application.");
    }

    // ── 9. browser shortcuts to the site ──────────────────────────────────

    /// <summary>
    /// A .url file opens the site in whatever browser the machine uses, so the
    /// address is never typed by hand. One goes on the all-users desktop here;
    /// an identical one is left beside the install folder, to be copied onto
    /// each worker's desktop - workers install nothing else.
    ///
    /// A failure here does not fail the install: the site is already running.
    /// </summary>
    private void CreateWebShortcuts(InstallOptions o)
    {
        _step("יצירת קיצורי דרך לאתר");

        string content =
            "[InternetShortcut]\r\n" +
            $"URL={SiteAddress(o)}\r\n";

        string desktop = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            WebShortcutName + ".url");

        foreach (var (path, what) in new[]
                 {
                     (desktop, "בשולחן העבודה"),
                     (WorkerShortcutPath(o), "להעתקה למחשבי העובדים"),
                 })
        {
            try
            {
                File.WriteAllText(path, content);
                _log($"נוצר קיצור דרך {what}: {path}");

                foreach (string oldName in OldWebShortcutNames)
                {
                    string old = Path.Combine(Path.GetDirectoryName(path)!, oldName + ".url");
                    if (File.Exists(old))
                    {
                        File.Delete(old);
                        _log($"הוסר קיצור הדרך הישן: {old}");
                    }
                }
            }
            catch (Exception ex)
            {
                _log($"שים לב: קיצור הדרך {what} לא נוצר ({ex.Message})");
            }
        }
    }

    // ── 10. the desktop app, for the manager ──────────────────────────────

    private void InstallDesktopApp(InstallOptions o)
    {
        _step("התקנת אפליקציית שולחן העבודה");

        if (!File.Exists(Path.Combine(o.DesktopSourceFolder, "MunicipalDiscount.exe")))
        {
            throw new InvalidOperationException(
                "בתיקיית המקור של אפליקציית שולחן העבודה אין MunicipalDiscount.exe.");
        }

        if (SameFolder(o.DesktopSourceFolder, o.DesktopTargetFolder))
        {
            _log("המקור והיעד זהים — לא הועתק דבר");
        }
        else
        {
            int copied = CopyFolder(o.DesktopSourceFolder, o.DesktopTargetFolder);
            _log($"הועתקו {copied} קבצים אל {o.DesktopTargetFolder}");
        }

        // The desktop app reads the same settings file, and its password must be
        // encrypted on this machine too - the same value works for both.
        string source = Path.Combine(o.TargetFolder, "appsettings.json");
        string destination = Path.Combine(o.DesktopTargetFolder, "appsettings.json");

        if (SameFolder(Path.GetDirectoryName(source)!, Path.GetDirectoryName(destination)!))
        {
            _log("קובץ ההגדרות כבר במקומו");
        }
        else
        {
            try
            {
                File.Copy(source, destination, overwrite: true);
                _log("קובץ ההגדרות הועתק גם לאפליקציית שולחן העבודה");
            }
            catch (IOException ex)
            {
                // The desktop app is open, most likely. Everything else is done
                // by now, so this is reported rather than thrown.
                _log($"שים לב: קובץ ההגדרות לא הועתק ({ex.Message.Trim()})");
                _log("יש לסגור את אפליקציית שולחן העבודה ולהריץ שוב, או להעתיק ידנית.");
            }
        }

        // Every run - an update too - removes the old shortcuts to the app and
        // makes a new one on the desktop (user, 2026-12-11).
        CreateShortcut(Path.Combine(o.DesktopTargetFolder, "MunicipalDiscount.exe"), "ניהול הנחות", o);
    }

    /// <summary>
    /// Every work folder both apps' parameters point to - imports, reports,
    /// legal files, helper files (worker details, banks, asset / service / debt
    /// kinds ...), logs, backups - is created here, in a full install and in an
    /// update (user, 2026-11-28). Before this the apps made each folder only
    /// when first used, so a file dialog opened in whatever folder Windows
    /// remembered.
    ///
    /// Only folders under the apps' own roots are made: C:\MonicipalYBD,
    /// C:\MunicipalDiscount and C:\Users\name\MonicipalYBD or \MunicipalDiscount.
    /// Files (a value with an extension) and the population-registry folder
    /// (made with its own permissions by CreateRegistryFolder) are skipped.
    /// </summary>
    private void CreateWorkFolders(InstallOptions o)
    {
        _step("תיקיות העבודה של שתי האפליקציות");

        // Folder -> its Hebrew name (HebrewFolderName; may be empty).
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string registry = "";
        using (var conn = new SqlConnection(ConnectionString(o)))
        {
            conn.Open();
            foreach (string table in new[] { "tbGAppSettings", "tbMainParameters" })
            {
                using var cmd = new SqlCommand($"SELECT [Key], [Value], [HebrewFolderName] FROM {table}", conn);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string key = reader.IsDBNull(0) ? "" : reader.GetString(0);
                    string value = reader.IsDBNull(1) ? "" : reader.GetString(1).Trim();
                    string hebrew = reader.IsDBNull(2) ? "" : reader.GetString(2).Trim();
                    if (key == "FamilyRegistryDir") registry = value;
                    else if (value.Length > 0 && (!folders.TryGetValue(value, out string? had) || had.Length == 0))
                        folders[value] = hebrew;
                }
            }
        }

        string? registryFull = registry.Length > 0 && Path.IsPathFullyQualified(registry)
            ? Path.GetFullPath(registry).TrimEnd('\\') + "\\" : null;

        int made = 0, existed = 0;
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (value, hebrew) in folders)
        {
            if (!IsWorkFolder(value)) continue;
            string full = Path.GetFullPath(value).TrimEnd('\\');
            if (registryFull != null &&
                (full + "\\").StartsWith(registryFull, StringComparison.OrdinalIgnoreCase)) continue;

            try
            {
                if (Directory.Exists(full)) existed++;
                else
                {
                    Directory.CreateDirectory(full);
                    made++;
                    _log($"נוצרה: {full}");
                }
                if (hebrew.Length > 0 && WriteHebrewName(full, hebrew)) named.Add(full);
                NameParentFolders(full, named);
            }
            catch (Exception ex)
            {
                _log($"שים לב: התיקייה {full} לא נוצרה ({ex.Message})");
            }
        }
        _log($"תיקיות עבודה: נוצרו {made}, היו קיימות {existed}, עם שם בעברית {named.Count}");
    }

    // The container folders, which have no parameter row of their own - the
    // same names the apps give them (YBD AppSettings.ParentFolders, Discount
    // FolderNames).
    private static readonly Dictionary<string, string> YbdParentNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = "ניהול גביה", ["Import"] = "יבוא", ["Reports"] = "דוחות",
        ["LegalProceedings"] = "הליכים משפטיים", ["HelperFiles"] = "קבצי עזר",
    };
    private static readonly Dictionary<string, string> DiscountParentNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = "ניהול הנחות",
    };

    /// <summary>The app root of <paramref name="full"/> and its first-level folders, by name.</summary>
    private void NameParentFolders(string full, HashSet<string> named)
    {
        var m = WorkRootPattern.Match(full);
        if (!m.Success) return;
        string root = full.Substring(0, m.Length).TrimEnd('\\');
        bool ybd = root.EndsWith("MonicipalYBD", StringComparison.OrdinalIgnoreCase);
        var names = ybd ? YbdParentNames : DiscountParentNames;

        if (!named.Contains(root) && WriteHebrewName(root, names[""])) named.Add(root);

        string rest = full.Length > root.Length ? full.Substring(root.Length + 1) : "";
        string first = rest.Split('\\')[0];
        if (first.Length > 0 && names.TryGetValue(first, out string? hebrew))
        {
            string folder = Path.Combine(root, first);
            if (!named.Contains(folder) && Directory.Exists(folder) && WriteHebrewName(folder, hebrew))
                named.Add(folder);
        }
    }

    /// <summary>
    /// Explorer shows <paramref name="folder"/> as <paramref name="hebrew"/>: a
    /// desktop.ini (UTF-16 with BOM, hidden + system) and the folder marked
    /// System - exactly what the apps write at startup (user, 2026-11-28: the
    /// folders made by the installer showed only their English names until an
    /// app was opened). A failure is not an error - the app writes it later.
    /// </summary>
    private static bool WriteHebrewName(string folder, string hebrew)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            string ini = Path.Combine(folder, "desktop.ini");
            if (File.Exists(ini)) File.SetAttributes(ini, FileAttributes.Normal);
            File.WriteAllText(ini, $"[.ShellClassInfo]\r\nLocalizedResourceName={hebrew}",
                new System.Text.UnicodeEncoding(false, true));
            File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
            var dir = new DirectoryInfo(folder);
            dir.Attributes |= FileAttributes.System;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex WorkRootPattern = new(
        @"^[A-Za-z]:\\(MonicipalYBD|MunicipalDiscount)(\\|$)|^[A-Za-z]:\\Users\\[^\\]+\\(MonicipalYBD|MunicipalDiscount)(\\|$)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly System.Text.RegularExpressions.Regex AppFolderPattern = new(
        @"\\app(\\|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A folder (no extension) under one of the apps' own roots.</summary>
    private static bool IsWorkFolder(string value)
    {
        if (!Path.IsPathFullyQualified(value)) return false;
        if (value.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        string full = Path.GetFullPath(value).TrimEnd('\\');
        if (Path.HasExtension(full)) return false;                    // a file (.exe, .json, .xlsx ...)
        if (AppFolderPattern.IsMatch(full)) return false;             // the apps' own folders
        return WorkRootPattern.IsMatch(full);
    }

    /// <summary>
    /// A shortcut on the all-users desktop. Done through WScript.Shell because
    /// a .lnk is a COM object and writing one by hand is not worth the code.
    /// First every older shortcut to the same program is removed (see
    /// RemoveOldShortcuts), so after an update the desktop never keeps one that
    /// opens an earlier copy.
    /// A failure here does not fail the install — the app is already in place.
    /// </summary>
    private void CreateShortcut(string targetExe, string name, InstallOptions o)
    {
        try
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            string linkPath = Path.Combine(desktop, name + ".lnk");

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                _log("שים לב: לא ניתן היה ליצור קיצור דרך בשולחן העבודה");
                return;
            }

            RemoveOldShortcuts(shellType, Path.GetFileName(targetExe), o);

            // WScript.Shell cannot save under a Hebrew file name when Windows'
            // language for non-Unicode programs is not Hebrew ("Unable to save
            // shortcut ?????.lnk" on the test machine, 2026-11-23). So it saves
            // under a plain name and the file is renamed - a rename has no
            // such limit.
            string tempPath = Path.Combine(desktop, $"setup-shortcut-{Guid.NewGuid():N}.lnk");

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic link = shell.CreateShortcut(tempPath);
            link.TargetPath = targetExe;
            link.WorkingDirectory = Path.GetDirectoryName(targetExe);
            link.Save();

            File.Move(tempPath, linkPath, overwrite: true);

            _log($"נוצר קיצור דרך: {linkPath}");
        }
        catch (Exception ex)
        {
            _log($"שים לב: קיצור הדרך לא נוצר ({ex.Message})");
        }
    }

    /// <summary>
    /// Deletes every .lnk that starts a program named <paramref name="exeName"/>
    /// - wherever that program sits (an earlier install folder, a copied demo
    /// folder) - from the all-users desktop, the desktop of the user running
    /// the installer, the manager's desktop, and both Start menus. Shortcuts to
    /// a developer's build (a path under \source\repos\) are left alone, so
    /// running the installer on the development machine does not remove them.
    /// One that cannot be read or deleted is reported and skipped.
    /// </summary>
    private void RemoveOldShortcuts(Type shellType, string exeName, InstallOptions o)
    {
        var folders = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        };
        if (!string.IsNullOrWhiteSpace(o.ManagerProfileFolder))
        {
            folders.Add(Path.Combine(o.ManagerProfileFolder, "Desktop"));
            folders.Add(Path.Combine(o.ManagerProfileFolder, "OneDrive", "Desktop"));
        }

        dynamic shell = Activator.CreateInstance(shellType)!;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in folders.Where(f => f.Length > 0 && Directory.Exists(f)))
        {
            bool recurse = !folder.EndsWith("Desktop", StringComparison.OrdinalIgnoreCase);
            IEnumerable<string> links;
            try
            {
                links = Directory.EnumerateFiles(folder, "*.lnk",
                    recurse ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).ToList();
            }
            catch (Exception ex)
            {
                _log($"שים לב: לא ניתן היה לבדוק קיצורי דרך ב-{folder} ({ex.Message})");
                continue;
            }

            foreach (string link in links)
            {
                if (!seen.Add(Path.GetFullPath(link))) continue;
                try
                {
                    string target = (string)shell.CreateShortcut(link).TargetPath ?? "";
                    if (!string.Equals(Path.GetFileName(target), exeName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (target.Contains(@"\source\repos\", StringComparison.OrdinalIgnoreCase)) continue;
                    File.Delete(link);
                    _log($"הוסר קיצור דרך ישן: {link} (הפנה אל {target})");
                }
                catch (Exception ex)
                {
                    _log($"שים לב: קיצור הדרך {link} לא הוסר ({ex.Message})");
                }
            }
        }
    }

    // ── 11. the collection app (MonicipalYBD) ─────────────────────────────

    /// <summary>
    /// MonicipalYBD shares the database but not the settings file: its
    /// appsettings.json carries ReportsBaseFolder as well, and its password is
    /// encrypted with its own entropy. So the copied file is edited in place -
    /// the connection block replaced, every other key kept.
    ///
    /// Three of its settings in tbGAppSettings are paths on whichever machine
    /// last saved them (the Python exe, its scripts, the asset-kinds JSON); a
    /// restored database brings the development machine's. They are pointed at
    /// this install.
    /// </summary>
    private void InstallYbdApp(InstallOptions o)
    {
        _step("התקנת אפליקציית הגביה (MonicipalYBD)");

        const string exeName = "MonicipalYBD.exe";

        if (!File.Exists(Path.Combine(o.YbdSourceFolder, exeName)))
            throw new InvalidOperationException($"בתיקיית המקור של אפליקציית הגביה אין {exeName}.");

        string settingsPath = Path.Combine(o.YbdTargetFolder, "appsettings.json");

        if (SameFolder(o.YbdSourceFolder, o.YbdTargetFolder))
        {
            _log("המקור והיעד זהים — לא הועתק דבר");
        }
        else
        {
            if (File.Exists(settingsPath))
            {
                File.Copy(settingsPath, settingsPath + ".bak", overwrite: true);
                _log("קובץ ההגדרות הקודם נשמר כ-appsettings.json.bak");
            }

            try
            {
                int copied = CopyFolder(o.YbdSourceFolder, o.YbdTargetFolder);
                _log($"הועתקו {copied} קבצים אל {o.YbdTargetFolder}");
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException(
                    $"ההעתקה נכשלה — ייתכן שאפליקציית הגביה פתוחה. יש לסגור אותה ולהריץ שוב.\n\n{ex.Message}");
            }
        }

        // An update keeps the municipality's settings file as it was (its
        // ReportsBaseFolder included) and leaves paths alone. (No earlier
        // settings file = the app is new on this machine, so it is set up in
        // full even during an update.) A missing shortcut is made - the
        // 2026.11.1 installer could not, on the test machine (user, 2026-11-28);
        // the work folders are made by CreateWorkFolders.
        if (o.UpdateOnly && File.Exists(settingsPath + ".bak"))
        {
            File.Copy(settingsPath + ".bak", settingsPath, overwrite: true);
            _log("קובץ ההגדרות הקיים הוחזר למקומו — לא שונה דבר");
            CreateShortcut(Path.Combine(o.YbdTargetFolder, exeName), "ניהול גביית ארנונה", o);
            return;
        }

        // The connection block, with the password encrypted for THIS machine
        // under MonicipalYBD's own entropy. Every other key stays as shipped.
        JsonObject settings = File.Exists(settingsPath)
            ? JsonNode.Parse(File.ReadAllText(settingsPath)) as JsonObject ?? new JsonObject()
            : new JsonObject();

        settings["ConnectionString"] = new JsonObject
        {
            ["Server"] = o.SqlServer,
            ["Database"] = o.SqlDatabase,
            ["User"] = o.SqlUser,
            ["EncryptedPassword"] = MonicipalYBD.Classes.Security.SecretProtector.Encrypt(o.SqlPassword),
            ["AdditionalOptions"] = "Encrypt=False;Trust Server Certificate=True",
        };

        File.WriteAllText(settingsPath,
            settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        _log($"נכתב: {settingsPath}");

        UpdateYbdPaths(o);
        CreateYbdFolders(o);

        CreateShortcut(Path.Combine(o.YbdTargetFolder, exeName), "ניהול גביית ארנונה", o);
    }

    /// <summary>
    /// The collection app's own folders in C:\MonicipalYBD, made at install
    /// rather than on first use: logs, backups, config. The paths are the
    /// tbGAppSettings rows.
    ///
    /// Until 2026-11-27 this also shared the two phone-call folders with the
    /// workers; they now answer in the web app (page "שיחות גבייה"), so
    /// nothing is shared. Shares left by an older install are not removed.
    /// </summary>
    private void CreateYbdFolders(InstallOptions o)
    {
        _step("תיקיות אפליקציית הגביה");

        var paths = new Dictionary<string, string>();
        using (var conn = new SqlConnection(ConnectionString(o)))
        {
            conn.Open();
            using var cmd = new SqlCommand(
                "SELECT [Key], [Value] FROM tbGAppSettings WHERE [Key] IN " +
                "(N'LogsFolder', N'BackupDir', N'ConfigDir')", conn);
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
                if (!rd.IsDBNull(1) && rd.GetString(1).Trim().Length > 0)
                    paths[rd.GetString(0)] = rd.GetString(1).Trim();
        }

        foreach (string key in new[] { "LogsFolder", "BackupDir", "ConfigDir" })
        {
            if (!paths.TryGetValue(key, out string? dir)) continue;
            Directory.CreateDirectory(dir);
            _log($"{key}: {dir}");
        }
    }

    private void UpdateYbdPaths(InstallOptions o)
    {
        string scripts = Path.Combine(o.YbdTargetFolder, "PythonScripts", "PythonScripts", "Scripts") + "\\";
        string assetKinds = Path.Combine(o.YbdTargetFolder, "AssetsKind 3.json");

        using var conn = new SqlConnection(ConnectionString(o));
        conn.Open();

        SetYbdSetting(conn, "PythonScriptsDir", scripts);
        SetYbdSetting(conn, "AssetsKindJsonPath", assetKinds);

        // YBD's "הנחות" button starts the discounts app from this path
        // (0017_discount_exe_path.sql). Only when it is installed in this run;
        // a path set by an earlier install is left as it is.
        if (o.InstallDesktop)
            SetYbdSetting(conn, "DiscountExePath",
                Path.Combine(o.DesktopTargetFolder, "MunicipalDiscount.exe"));

        string? python = FindPython();
        if (python is not null)
        {
            SetYbdSetting(conn, "PythonExePath", python);
        }
        else
        {
            _log("שים לב: Python לא נמצא במחשב זה.");
            _log("  כפתורי העיבוד והייבוא באפליקציית הגביה צריכים אותו (pandas, openpyxl, pyodbc).");
            _log("  לאחר התקנת Python יש להריץ את ההתקנה שוב, או לעדכן את PythonExePath בפרמטרים של האפליקציה.");
        }
    }

    /// <summary>
    /// Only UPDATE: the rows come from the database scripts (0002 and later).
    /// </summary>
    private void SetYbdSetting(SqlConnection conn, string key, string value)
    {
        using var cmd = new SqlCommand(
            "UPDATE tbGAppSettings SET [Value] = @value WHERE [Key] = @key", conn);
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@value", value);

        int rows = cmd.ExecuteNonQuery();
        _log(rows > 0 ? $"{key} = {value}" : $"{key} — אין שורה, האפליקציה תיצור אותה בהפעלה הראשונה");
    }

    /// <summary>
    /// The real python.exe, via the py launcher first and then PATH. The
    /// "python" Windows puts in WindowsApps is a Store shortcut, not Python,
    /// and is refused.
    /// </summary>
    private static string? FindPython()
    {
        foreach (var (exe, args) in new[]
                 {
                     ("py", "-3 -c \"import sys; print(sys.executable)\""),
                     ("python", "-c \"import sys; print(sys.executable)\""),
                 })
        {
            try
            {
                var (ok, output) = Run(exe, args);
                string path = output.Trim().Split('\n')[0].Trim();

                if (ok && File.Exists(path) &&
                    !path.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
                {
                    return path;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // not installed under this name
            }
        }

        return null;
    }

    // ── 12. the collection app's scheduled tasks ──────────────────────────

    /// <summary>
    /// The four nightly runs, at the times they had on the development machine,
    /// and the weekly database backup (Days = "SUN"; null = every day).
    /// Keep in sync with MonicipalYBD's ScheduledTaskManager.StandardTasks.
    ///
    /// Names keep the "MonicipalYBD - " prefix: that is how the app's own
    /// תיזמון משימות screen finds them.
    /// </summary>
    private static readonly (string Name, string Flag, string Time, string? Days)[] YbdTasks =
    {
        // In this order: report 24 builds the rows, the arrangements (154) are
        // written onto them, then the bank answers (376), the reports last.
        ("MonicipalYBD - עידכון ק_חייבים דוח 24",      "--import-outstanding",       "17:00", null),
        ("MonicipalYBD - עדכון תקבולים דחויים",        "--import-deferred-payments", "17:30", null),
        ("MonicipalYBD - עידכון עיקולי בנקים",         "--import-bank-foreclosure",  "18:00", null),
        ("MonicipalYBD - עדכון תיקי הוצלפ",            "--import-legal-cases",       "18:20", null),
        ("MonicipalYBD - Daily Reports",               "--generate-lists",           "18:40", null),
        ("MonicipalYBD - גיבוי שבועי",                 "--backup",                   "13:00", "SUN"),
    };

    /// <summary>
    /// The account the runs use and what it may touch. The dedicated account
    /// (YbdRunnerAccount — the default) is created here with a fresh password;
    /// it needs a Python installed for all users, not inside one person's
    /// profile. Then: Modify on the app's data folder, and Modify for SQL Server
    /// itself on the backup folder (BACKUP DATABASE writes the file as the
    /// service). No access to the population registry: it is never backed up
    /// (user, 2026-10-10), and nothing the runs do needs it.
    /// </summary>
    private void PrepareRunAccount(InstallOptions o)
    {
        const string DataRoot = @"C:\MonicipalYBD";

        if (YbdRunnerAccount.IsDedicated(o.TaskAccount))
        {
            using (var conn = new SqlConnection(ConnectionString(o)))
            {
                conn.Open();
                using var cmd = new SqlCommand(
                    "SELECT [Value] FROM tbGAppSettings WHERE [Key] = N'PythonExePath'", conn);
                string python = cmd.ExecuteScalar() as string ?? "";
                if (python.StartsWith(@"C:\Users\", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"Python מותקן בתוך תיקיית משתמש ({python}), ולכן חשבון ההרצה {YbdRunnerAccount.Name} לא יוכל להשתמש בו.\n" +
                        "יש להתקין את Python מחדש עם הסימון \"Install for all users\" ולהריץ את ההתקנה שוב.");
            }

            var (account, password) = YbdRunnerAccount.Ensure(_log);
            o.TaskAccount = account;
            o.TaskPassword = password;
        }

        YbdRunnerAccount.Grant(o.TaskAccount, DataRoot, FileSystemRights.Modify, _log);

        // The nightly imports read, and the reports write, the manager's work
        // folder (SetWorkFolders). Windows lets an account reach a granted
        // folder inside another user's profile by its full path.
        YbdRunnerAccount.Grant(o.TaskAccount, YbdWorkRoot(o), FileSystemRights.Modify, _log);

        using (var conn = new SqlConnection(ConnectionString(o)))
        {
            conn.Open();
            using var cmd = new SqlCommand(
                "SELECT (SELECT [Value] FROM tbGAppSettings WHERE [Key] = N'BackupDir'), " +
                "(SELECT TOP 1 service_account FROM sys.dm_server_services WHERE servicename LIKE N'SQL Server (%')", conn);
            using var rd = cmd.ExecuteReader();
            if (rd.Read())
            {
                string backupDir = rd.IsDBNull(0) || rd.GetString(0).Length == 0
                    ? Path.Combine(DataRoot, "Backups") : rd.GetString(0);
                string? service = rd.IsDBNull(1) ? null : rd.GetString(1);
                Directory.CreateDirectory(backupDir);
                if (service is not null && !service.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase))
                    YbdRunnerAccount.Grant(service, backupDir, FileSystemRights.Modify, _log);
            }
        }
    }

    /// <summary>
    /// Registered through the Task Scheduler's own COM interface rather than
    /// schtasks.exe, so the account's password is handed to Windows directly
    /// and never appears on a command line.
    ///
    /// Logon type "password" = run whether the user is logged on or not.
    /// Re-registering replaces a task of the same name; nothing is duplicated.
    /// </summary>
    private void CreateYbdTasks(InstallOptions o)
    {
        const int CreateOrUpdate = 6;       // TASK_CREATE_OR_UPDATE
        const int LogonPassword = 1;        // TASK_LOGON_PASSWORD

        string exe = Path.Combine(o.YbdTargetFolder, "MonicipalYBD.exe");

        Type? schedulerType = Type.GetTypeFromProgID("Schedule.Service");
        if (schedulerType is null)
            throw new InvalidOperationException("שירות מתזמן המשימות של Windows אינו זמין.");

        dynamic scheduler = Activator.CreateInstance(schedulerType)!;
        scheduler.Connect();
        dynamic root = scheduler.GetFolder("\\");

        // SQL Server Standard and up, on this computer: the runs are SQL Server
        // Agent jobs (user's decision, 2026-10-08) — and Windows tasks of the
        // same names are removed, or every action would run twice.
        _step("חשבון ההרצה של המשימות המתוזמנות");
        PrepareRunAccount(o);

        string cs = ConnectionString(o);
        if (YbdAgentJobs.ServerHasAgent(cs))
        {
            _step("יצירת משימות מתוזמנות ב-SQL Server Agent");
            YbdAgentJobs.Create(cs, exe, o.TaskAccount, o.TaskPassword, YbdTasks, _log);
            foreach (var (name, _, _, _) in YbdTasks)
            {
                try { root.DeleteTask(name, 0); _log($"נמחקה משימת Windows ישנה: {name}"); }
                catch { /* there was none */ }
            }
            return;
        }

        _step("יצירת משימות מתוזמנות לאפליקציית הגביה");

        foreach (var (name, flag, time, days) in YbdTasks)
        {
            string xml = YbdTaskXml(exe, flag, time, days, o.TaskAccount);

            try
            {
                root.RegisterTask(name, xml, CreateOrUpdate,
                                  o.TaskAccount, o.TaskPassword, LogonPassword, Type.Missing);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"המשימה '{name}' לא נוצרה.\n" +
                    "הסיבה הנפוצה: שם משתמש או סיסמה של Windows שגויים.\n\n" + ex.Message);
            }

            _log($"{time}  {name}");
        }

        _log($"המשימות ירוצו תחת {o.TaskAccount}, גם כשאיש אינו מחובר");
    }

    private static string YbdTaskXml(string exe, string flag, string time, string? days, string account)
    {
        static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? "";

        // Today's date at the task's time: the first run is tonight, or
        // tomorrow if that time has passed. StartWhenAvailable catches up a run
        // missed while the machine was off.
        string start = $"{DateTime.Today:yyyy-MM-dd}T{time}:00";

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>{Esc(flag)}</Description>
              </RegistrationInfo>
              <Triggers>
                <CalendarTrigger>
                  <StartBoundary>{start}</StartBoundary>
                  <Enabled>true</Enabled>
                  {(days == null
                      ? "<ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>"
                      : "<ScheduleByWeek><WeeksInterval>1</WeeksInterval><DaysOfWeek><Sunday /></DaysOfWeek></ScheduleByWeek>")}
                </CalendarTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{Esc(account)}</UserId>
                  <LogonType>Password</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT72H</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{Esc(exe)}</Command>
                  <Arguments>{Esc(flag)}</Arguments>
                  <WorkingDirectory>{Esc(Path.GetDirectoryName(exe)!)}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    // ── running the Windows tools ─────────────────────────────────────────

    private static (bool Ok, string Output) Run(string fileName, string arguments)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = Process.Start(psi);
        if (process is null) return (false, "");

        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();

        return (process.ExitCode == 0, output);
    }

    /// <summary>Same, but a failure stops the install and says what failed.</summary>
    private void Require(string fileName, string arguments)
    {
        var (ok, output) = Run(fileName, arguments);
        if (ok) return;

        throw new InvalidOperationException(
            $"הפקודה נכשלה:\n{fileName} {arguments}\n\n{output.Trim()}");
    }
}
