namespace MunicipalDiscountWeb.Setup;

/// <summary>
/// Everything the operator typed on the form, handed to <see cref="Installer"/>
/// as one object so the install steps never read the UI.
/// </summary>
public class InstallOptions
{
    // ── where the published app comes from, and where it goes ──
    public string SourceFolder { get; set; } = "";
    public string TargetFolder { get; set; } = "";

    // ── the protected folder for the population-registry workbook ──
    public string RegistryFolder { get; set; } = "";
    public string RegistryFileName { get; set; } = "";

    /// <summary>
    /// A Windows account that may READ the registry folder besides the
    /// administrators (it cannot replace the file). Empty for none.
    /// </summary>
    public string RegistryReaderAccount { get; set; } = "";

    /// <summary>
    /// The account (a user or a group) that replaces the registry file every
    /// month - usually IT (user, 2026-11-28). It may add, replace and delete
    /// files in the folder, but not delete the folder or change its
    /// permissions. Empty when IT works as a local administrator anyway.
    /// </summary>
    public string RegistryWriterAccount { get; set; } = "";

    // ── the database ──
    public string SqlServer { get; set; } = "";
    public string SqlDatabase { get; set; } = "";
    public string SqlUser { get; set; } = "";
    public string SqlPassword { get; set; } = "";

    /// <summary>
    /// The numbered database scripts (package\Database\Migrations). The
    /// installer creates the database from them when it is missing and runs
    /// the new ones on an existing database — see DatabaseMigrator.
    /// </summary>
    public string MigrationsFolder { get; set; } = "";

    /// <summary>
    /// Take the password from the appsettings.json already in the install folder
    /// instead of typing it again. It is stored encrypted for THIS machine, so
    /// this only works when the app was installed here before - a first install,
    /// or a move to another machine, has to be given the password.
    /// </summary>
    public bool UseExistingPassword { get; set; }

    // ── the service ──
    public string ServiceName { get; set; } = "MunicipalDiscountWeb";
    public int Port { get; set; } = 5000;

    /// <summary>
    /// The manager's Windows profile (C:\Users\name). The folders they work
    /// with every day - imports, reports, legal files - are created in it, as
    /// MonicipalYBD\ and MunicipalDiscount\, beside Downloads where the
    /// municipal system saves its files (user, 2026-11-02).
    /// </summary>
    public string ManagerProfileFolder { get; set; } = "";

    // ── the desktop app, for the manager's own machine ──
    public bool InstallDesktop { get; set; }
    public string DesktopSourceFolder { get; set; } = "";
    public string DesktopTargetFolder { get; set; } = "";

    // ── the collection app (MonicipalYBD), same database ──
    public bool InstallYbd { get; set; }
    public string YbdSourceFolder { get; set; } = "";
    public string YbdTargetFolder { get; set; } = "";

    // ── its scheduled tasks (daily reports and the three imports) ──
    public bool CreateYbdTasks { get; set; }

    /// <summary>
    /// The Windows account the tasks run as. They run whether or not anyone
    /// is logged on, so Windows needs this account's password once, to store.
    /// </summary>
    public string TaskAccount { get; set; } = "";
    public string TaskPassword { get; set; } = "";

    /// <summary>
    /// A version update of an installation already on this machine: the files
    /// are replaced and the new database scripts run (after a backup), and
    /// nothing the municipality has set is touched — settings files are kept
    /// as they were, no parameters, paths, folders, shares, shortcuts,
    /// firewall rule or scheduled tasks are written.
    /// </summary>
    public bool UpdateOnly { get; set; }

    // ── the GoSupport license handler (package\license\GoSupportLicense.exe) ──
    public string LicenseSourceFolder { get; set; } = "";
}
