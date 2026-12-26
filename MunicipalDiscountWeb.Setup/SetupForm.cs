namespace MunicipalDiscountWeb.Setup;

/// <summary>
/// The install screen: every value on one page, then one button.
///
/// The UI is built in code rather than in a .Designer.cs file — this app is
/// installed once or twice and never opened again, and a designer file would
/// be one more thing to keep in step for no gain.
/// </summary>
public class SetupForm : Form
{
    private readonly TextBox _source = Field();
    private readonly TextBox _target = Field();
    private readonly TextBox _registryFolder = Field();
    private readonly TextBox _registryFile = Field();
    private readonly TextBox _registryReader = Field();
    private readonly TextBox _registryWriter = Field();

    /// <summary>
    /// A dropdown of the SQL Server instances found on this machine, and still
    /// typeable: a remote server, or an instance the registry does not show.
    /// </summary>
    private readonly ComboBox _sqlServer = new()
    {
        Dock = DockStyle.Fill,
        Margin = new Padding(3, 3, 3, 6),
        RightToLeft = RightToLeft.No,
        DropDownStyle = ComboBoxStyle.DropDown,
        FlatStyle = FlatStyle.Standard,
    };
    private readonly TextBox _sqlDatabase = Field();
    private readonly TextBox _sqlUser = Field();
    private readonly TextBox _sqlPassword = Field();

    private readonly TextBox _port = Field();

    /// <summary>
    /// Reuse the password stored in the install folder's appsettings.json —
    /// available only when one is there and readable on this machine.
    /// </summary>
    private readonly CheckBox _useExistingPassword = new()
    {
        Text = "השתמש בסיסמה השמורה בתיקיית ההתקנה",
        AutoSize = true,
        RightToLeft = RightToLeft.Yes,
    };

    /// <summary>
    /// The password arrives pasted from the municipality's preparation, and a
    /// masked box gives no way to see whether the paste landed.
    /// </summary>
    private readonly CheckBox _showPassword = new()
    {
        Text = "הצג סיסמה",
        AutoSize = true,
        RightToLeft = RightToLeft.Yes,
    };

    /// <summary>
    /// Checks the database on its own, before the install starts creating
    /// folders and services - a wrong server or password is the likeliest
    /// mistake and the cheapest one to catch early.
    /// </summary>
    private readonly Button _testDatabase = new()
    {
        Text = "בדוק חיבור",
        Height = 26,
        Dock = DockStyle.Fill,
    };

    /// <summary>
    /// The database on its own: create it if missing, run the scripts it has
    /// not had, verify it — without installing or copying any app. For a new
    /// municipality before the apps, a repair, or a check that it is complete.
    /// </summary>
    private readonly Button _migrateDatabase = new()
    {
        Text = "יצירה / עדכון מסד נתונים",
        Height = 26,
    };

    /// <summary>
    /// Last resort when nobody can log in (every admin deleted, or the admin
    /// password lost): user "admin" with password "admin", active and admin.
    /// </summary>
    private readonly Button _resetAdmin = new()
    {
        Text = "איפוס משתמש admin",
        Height = 26,
    };

    private readonly CheckBox _installDesktop = new()
    {
        Text = "להתקין גם את אפליקציית שולחן העבודה (למנהל)",
        AutoSize = true,
        RightToLeft = RightToLeft.Yes,
    };

    private readonly TextBox _desktopSource = Field();
    private readonly TextBox _desktopTarget = Field();

    private readonly TextBox _managerProfile = Field();

    private readonly CheckBox _installYbd = new()
    {
        Text = "להתקין גם את אפליקציית הגביה (MonicipalYBD)",
        AutoSize = true,
        RightToLeft = RightToLeft.Yes,
    };

    private readonly TextBox _ybdSource = Field();
    private readonly TextBox _ybdTarget = Field();

    private readonly CheckBox _createYbdTasks = new()
    {
        Text = "ליצור את המשימות המתוזמנות (דוחות יומיים וייבוא לילי)",
        AutoSize = true,
        RightToLeft = RightToLeft.Yes,
    };

    private readonly TextBox _taskAccount = Field();
    private readonly TextBox _taskPassword = Field();

    /// <summary>
    /// Offered when this machine already has an installation (its settings
    /// file is in the install folder and its password readable here), and
    /// then ticked: files and database only, nothing else touched.
    /// </summary>
    private readonly CheckBox _updateOnly = new()
    {
        Text = "עדכון גרסה בלבד — קבצים ומסד נתונים (ההגדרות, התיקיות והמשימות נשארות)",
        AutoSize = true,
        RightToLeft = RightToLeft.Yes,
        Enabled = false,
    };

    private readonly Label _existingNote = new()
    {
        Text = "לא נמצאה התקנה קודמת במחשב זה — התקנה מלאה.",
        AutoSize = true,
        ForeColor = Color.DimGray,
        Margin = new Padding(3, 0, 3, 6),
    };

    // ── the GoSupport license ──
    private readonly TextBox _fingerprint = new()
    {
        Dock = DockStyle.Fill,
        Margin = new Padding(3, 3, 3, 6),
        ReadOnly = true,
        BackColor = Color.White,
        Font = new Font("Consolas", 10F),
        RightToLeft = RightToLeft.No,
        TextAlign = HorizontalAlignment.Left,
    };

    private readonly Button _copyFingerprint = new() { Text = "העתק", AutoSize = true, Margin = new Padding(0, 0, 12, 0) };
    private readonly Button _loadLicense = new() { Text = "טעינת קובץ רישיון...", AutoSize = true, Margin = new Padding(0, 0, 12, 0) };

    private readonly Label _licenseStatus = new()
    {
        Text = "",
        AutoSize = true,
        ForeColor = Color.DimGray,
        Margin = new Padding(3, 0, 3, 6),
    };

    private string _licenseSourceFolder = "";

    /// <summary>The explanation of every field and button (SetTips).</summary>
    private readonly ToolTip _tip = new() { InitialDelay = 400, ReshowDelay = 100, AutoPopDelay = 30000 };

    private readonly Button _install = new()
    {
        Text = "התקן",
        Height = 34,
        BackColor = Color.FromArgb(42, 82, 152),
        ForeColor = Color.White,
        FlatStyle = FlatStyle.Flat,
        Font = new Font("Tahoma", 10F, FontStyle.Bold),
    };

    private readonly Label _stepLabel = new()
    {
        Text = "",
        AutoSize = false,
        Height = 22,
        ForeColor = Color.FromArgb(42, 82, 152),
        Font = new Font("Tahoma", 9F, FontStyle.Bold),
        TextAlign = ContentAlignment.MiddleRight,
    };

    private readonly TextBox _log = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        BackColor = Color.White,
        Font = new Font("Consolas", 9F),
        RightToLeft = RightToLeft.No,
        Dock = DockStyle.Fill,
    };

    public SetupForm()
    {
        Text = $"התקנת מערכת הנחות ארנונה — {Installer.PackageVersionDisplay}";
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = new Font("Tahoma", 9F);
        BackColor = Color.FromArgb(243, 246, 251);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(760, 620);
        Size = new Size(820, 760);

        // Order matters: the LAST control added takes its place first, so the
        // header sits at the top and the button strip at the bottom, and the
        // fields get whatever is left - never the other way round.
        Controls.Add(BuildFieldsArea());
        Controls.Add(BuildLog());
        Controls.Add(BuildButtonBar());
        Controls.Add(BuildHeader());

        FillDefaults();
        SetTips();

        _install.Click += OnInstallClick;

        _showPassword.CheckedChanged += (_, _) =>
            _sqlPassword.UseSystemPasswordChar = !_showPassword.Checked;

        _testDatabase.Click += OnTestDatabaseClick;
        _migrateDatabase.Click += OnMigrateDatabaseClick;
        _resetAdmin.Click += OnResetAdminClick;
        _copyFingerprint.Click += OnCopyFingerprintClick;
        _loadLicense.Click += OnLoadLicenseClick;

        _useExistingPassword.CheckedChanged += (_, _) =>
        {
            _sqlPassword.Enabled = !_useExistingPassword.Checked;
            _showPassword.Enabled = !_useExistingPassword.Checked;
        };
        _updateOnly.CheckedChanged += (_, _) => ApplyMode();
        _installDesktop.CheckedChanged += (_, _) =>
        {
            _desktopSource.Enabled = _installDesktop.Checked;
            _desktopTarget.Enabled = _installDesktop.Checked;
        };
        _installYbd.CheckedChanged += (_, _) =>
        {
            _ybdSource.Enabled = _installYbd.Checked;
            _ybdTarget.Enabled = _installYbd.Checked;
            _createYbdTasks.Enabled = _installYbd.Checked && !_updateOnly.Checked;
            UpdateTaskFields();
        };
        _createYbdTasks.CheckedChanged += (_, _) => UpdateTaskFields();

        // The server carries all three apps, so everything starts ticked. Set
        // after the handlers above, so the dependent boxes are enabled with them.
        _installDesktop.Checked = true;
        _createYbdTasks.Checked = true;
        _installYbd.Checked = true;

        DetectExistingInstall();
    }

    /// <summary>
    /// An installation already in the install folder: its server, database,
    /// user and port are filled in from its settings file, the stored password
    /// is used, and "update only" is offered - ticked, since running the
    /// package again on an installed machine is almost always an update.
    /// </summary>
    private void DetectExistingInstall()
    {
        var existing = Installer.FindExisting(_target.Text.Trim());
        if (existing is null) return;

        _sqlServer.Text = existing.Server;
        _sqlDatabase.Text = existing.Database;
        _sqlUser.Text = existing.User;
        _port.Text = existing.Port.ToString();
        _useExistingPassword.Checked = true;

        // An app not installed before is offered unticked; it can be ticked.
        _installDesktop.Checked = File.Exists(Path.Combine(_desktopTarget.Text.Trim(), "MunicipalDiscount.exe"));
        _installYbd.Checked = File.Exists(Path.Combine(_ybdTarget.Text.Trim(), "MonicipalYBD.exe"));

        _existingNote.Text = $"נמצאה התקנה קיימת במחשב זה ({existing.Server} / {existing.Database}).";
        _existingNote.ForeColor = Color.FromArgb(0, 110, 0);
        _updateOnly.Enabled = true;
        _updateOnly.Checked = true;
    }

    /// <summary>
    /// Update only: everything that would change the municipality's setup is
    /// greyed out - the values shown are the installed ones and are not written.
    /// </summary>
    private void ApplyMode()
    {
        bool update = _updateOnly.Checked;

        foreach (Control c in new Control[]
                 {
                     _target, _registryFolder, _registryFile, _registryReader, _registryWriter,
                     _sqlServer, _sqlDatabase, _sqlUser, _port, _managerProfile,
                     _useExistingPassword,
                 })
        {
            c.Enabled = !update;
        }

        if (update) _useExistingPassword.Checked = true;
        _sqlPassword.Enabled = !_useExistingPassword.Checked;
        _showPassword.Enabled = !_useExistingPassword.Checked;

        _createYbdTasks.Enabled = _installYbd.Checked && !update;
        UpdateTaskFields();

        _install.Text = update ? "עדכן גרסה" : "התקן";
    }

    // ── the screen ────────────────────────────────────────────────────────

    private static TextBox Field() => new()
    {
        Dock = DockStyle.Fill,
        Margin = new Padding(3, 3, 3, 6),
        RightToLeft = RightToLeft.No,
        TextAlign = HorizontalAlignment.Left,
    };

    private Control BuildHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = Color.FromArgb(42, 82, 152),
        };

        header.Controls.Add(new Label
        {
            // The version being installed, so the package can't be mistaken.
            Text = $"התקנת מערכת הנחות ארנונה — שרת המנהל  ·  מתקין {Installer.PackageVersionDisplay}",
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            Font = new Font("Tahoma", 12F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(16, 0, 16, 0),
        });

        return header;
    }

    /// <summary>
    /// The fields, in a panel that scrolls. A machine with a short screen used
    /// to push the install button out of sight, which made the app look broken.
    /// </summary>
    private Control BuildFieldsArea()
    {
        var host = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(14, 10, 14, 10),
            BackColor = Color.FromArgb(243, 246, 251),
        };

        var fields = BuildFields();
        fields.Dock = DockStyle.Top;
        host.Controls.Add(fields);
        return host;
    }

    /// <summary>
    /// Small while it is empty - the fields need the room more - and grown to
    /// full size the moment an install starts writing into it.
    /// </summary>
    private readonly Panel _logHost = new();

    private const int LogHeightIdle = 64;
    private const int LogHeightRunning = 220;

    private Control BuildLog()
    {
        var host = _logHost;
        host.Dock = DockStyle.Bottom;
        host.Height = LogHeightIdle;

        host.Padding = new Padding(14, 0, 14, 6);
        host.BackColor = Color.FromArgb(243, 246, 251);

        host.Controls.Add(_log);
        return host;
    }

    private Control BuildButtonBar()
    {
        var bar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 76,
            Padding = new Padding(14, 8, 14, 8),
            BackColor = Color.FromArgb(243, 246, 251),
        };

        _install.Dock = DockStyle.Top;
        _stepLabel.Dock = DockStyle.Bottom;

        bar.Controls.Add(_stepLabel);
        bar.Controls.Add(_install);

        return bar;
    }

    private Control BuildFields()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            BackColor = Color.White,
            Padding = new Padding(10, 8, 10, 8),
        };

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190F));   // set at the end
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40F));

        AddSection(grid, "רישיון");
        AddRow(grid, "טביעת האצבע של השרת:", _fingerprint);

        var licenseTools = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 2),
        };
        licenseTools.Controls.Add(_copyFingerprint);
        licenseTools.Controls.Add(_loadLicense);
        licenseTools.Controls.Add(new Label
        {
            Text = "שלחו לספק את טביעת האצבע לקבלת רישיון",
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 0),
        });
        grid.Controls.Add(licenseTools, 1, grid.RowCount);
        grid.SetColumnSpan(licenseTools, 2);
        grid.RowCount++;

        grid.Controls.Add(_licenseStatus, 1, grid.RowCount);
        grid.SetColumnSpan(_licenseStatus, 2);
        grid.RowCount++;

        AddSection(grid, "סוג ההתקנה");
        grid.Controls.Add(_existingNote, 0, grid.RowCount);
        grid.SetColumnSpan(_existingNote, 3);
        grid.RowCount++;
        grid.Controls.Add(_updateOnly, 0, grid.RowCount);
        grid.SetColumnSpan(_updateOnly, 3);
        grid.RowCount++;

        AddSection(grid, "קבצי האפליקציה");
        AddRow(grid, "תיקיית המקור (publish):", _source, browse: true);
        AddRow(grid, "תיקיית ההתקנה:", _target, browse: true);

        AddSection(grid, "קובץ רישום אוכלוסין");
        AddRow(grid, "תיקייה מאובטחת:", _registryFolder, browse: true);
        AddRow(grid, "שם הקובץ:", _registryFile);
        AddRow(grid, "חשבון לעדכון הקובץ - מחשוב (רשות):", _registryWriter);
        AddRow(grid, "חשבון קריאה נוסף (רשות):", _registryReader);

        AddSection(grid, "מסד הנתונים");
        AddRow(grid, "שרת SQL:", _sqlServer);
        AddRow(grid, "מסד נתונים:", _sqlDatabase);
        AddRow(grid, "משתמש:", _sqlUser);
        AddRow(grid, "סיסמה:", _sqlPassword);
        _sqlPassword.UseSystemPasswordChar = true;

        grid.Controls.Add(_useExistingPassword, 1, grid.RowCount);
        grid.SetColumnSpan(_useExistingPassword, 2);
        grid.RowCount++;

        var databaseTools = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 6),
        };

        _testDatabase.AutoSize = true;
        _testDatabase.Dock = DockStyle.None;
        _testDatabase.Margin = new Padding(0, 0, 12, 0);
        _showPassword.Margin = new Padding(0, 5, 0, 0);

        _migrateDatabase.AutoSize = true;
        _migrateDatabase.Margin = new Padding(0, 0, 12, 0);
        _resetAdmin.AutoSize = true;
        _resetAdmin.Margin = new Padding(0, 0, 12, 0);

        databaseTools.Controls.Add(_testDatabase);
        databaseTools.Controls.Add(_migrateDatabase);
        databaseTools.Controls.Add(_resetAdmin);
        databaseTools.Controls.Add(_showPassword);

        grid.Controls.Add(databaseTools, 1, grid.RowCount);
        grid.SetColumnSpan(databaseTools, 2);
        grid.RowCount++;

        AddSection(grid, "השירות");
        AddRow(grid, "פורט:", _port);

        AddSection(grid, "תיקיות העבודה (ייבוא, דוחות)");
        AddRow(grid, "תיקיית המשתמש של המנהל:", _managerProfile, browse: true);

        AddSection(grid, "אפליקציית שולחן העבודה");
        grid.Controls.Add(_installDesktop, 1, grid.RowCount);
        grid.SetColumnSpan(_installDesktop, 2);
        grid.RowCount++;

        AddRow(grid, "תיקיית המקור:", _desktopSource, browse: true);
        AddRow(grid, "תיקיית ההתקנה:", _desktopTarget, browse: true);

        _desktopSource.Enabled = false;
        _desktopTarget.Enabled = false;

        AddSection(grid, "אפליקציית הגביה");
        grid.Controls.Add(_installYbd, 1, grid.RowCount);
        grid.SetColumnSpan(_installYbd, 2);
        grid.RowCount++;

        AddRow(grid, "תיקיית המקור:", _ybdSource, browse: true);
        AddRow(grid, "תיקיית ההתקנה:", _ybdTarget, browse: true);

        _ybdSource.Enabled = false;
        _ybdTarget.Enabled = false;

        grid.Controls.Add(_createYbdTasks, 1, grid.RowCount);
        grid.SetColumnSpan(_createYbdTasks, 2);
        grid.RowCount++;

        AddRow(grid, "חשבון Windows להרצה:", _taskAccount);
        AddRow(grid, "סיסמת החשבון (לא לחשבון הייעודי):", _taskPassword);
        _taskPassword.UseSystemPasswordChar = true;

        _createYbdTasks.Enabled = false;
        _taskAccount.Enabled = false;
        _taskPassword.Enabled = false;

        // As wide as the longest caption, so each one stays on a single line.
        grid.ColumnStyles[0].Width = _captions.Values.Max(l => TextRenderer.MeasureText(l.Text, Font).Width) + 10;

        return grid;
    }

    // ── the explanations ──────────────────────────────────────────────────

    private readonly Dictionary<Control, Label> _captions = new();

    // On the caption beside the field as well as on the field itself.
    private void Tip(Control c, string text)
    {
        _tip.SetToolTip(c, text);
        if (_captions.TryGetValue(c, out Label? caption)) _tip.SetToolTip(caption, text);

        // Windows shows no tooltip on a greyed-out control - its mouse moves go to
        // the panel behind it - so the panel shows it (update mode greys out many).
        if (c.Parent is { } panel && _tipPanels.Add(panel))
            panel.MouseMove += (_, e) =>
            {
                var under = panel.GetChildAtPoint(e.Location);
                string wanted = under is { Enabled: false } ? _tip.GetToolTip(under) ?? "" : "";
                if (_tip.GetToolTip(panel) != wanted) _tip.SetToolTip(panel, wanted);
            };
    }

    private readonly HashSet<Control> _tipPanels = new();

    private void SetTips()
    {
        Tip(_existingNote,
            "המתקין מחפש התקנה קודמת בתיקיית ההתקנה של האתר.\n" +
            "אם נמצאה — הנתונים שלה מולאו כאן, ואפשר לעדכן גרסה בלבד.");
        Tip(_updateOnly,
            "מסומן: מוחלפים רק קבצי האפליקציות, ומסד הנתונים מתעדכן.\n" +
            "ההגדרות, התיקיות והמשימות המתוזמנות לא משתנות.\n" +
            "לא מסומן: התקנה מלאה לפי כל השדות במסך.\n" +
            "זמין רק כשיש כבר התקנה במחשב הזה.");
        Tip(_source,
            "התיקייה app שבתוך חבילת ההתקנה — קבצי האתר החדשים.\n" +
            "מתמלאת לבד; בדרך כלל אין צורך לשנות.");
        Tip(_target,
            "לכאן יועתק האתר, ומכאן הוא ירוץ.\n" +
            "מומלץ להשאיר את ברירת המחדל.");
        Tip(_registryFolder,
            "התיקייה שבה נשמר קובץ רישום האוכלוסין.\n" +
            "המתקין יוצר אותה וחוסם את הגישה אליה:\n" +
            "רק מנהלי המחשב, המערכת והחשבונות שכאן למטה.");
        Tip(_registryFile,
            "השם המדויק של קובץ האקסל, כולל הסיומת.\n" +
            "את הקובץ עצמו מעתיקים לתיקייה אחרי ההתקנה.");
        Tip(_registryWriter,
            "חשבון Windows (או קבוצה) של מי שמחליף את הקובץ כל חודש,\n" +
            "למשל DOMAIN\\IT-Registry.\n" +
            "אפשר להשאיר ריק אם הוא מנהל במחשב הזה.");
        Tip(_registryReader,
            "חשבון Windows נוסף שיוכל לקרוא את הקובץ, אבל לא לשנות אותו.\n" +
            "אפשר להשאיר ריק.");
        Tip(_sqlServer,
            "השרת שבו נמצא מסד הנתונים. ברשימה: השרתים שנמצאו במחשב הזה.\n" +
            "שרת במחשב אחר — מקלידים את שמו, למשל SERVER\\SQLEXPRESS.");
        Tip(_sqlDatabase,
            "שם מסד הנתונים המשותף לכל האפליקציות.\n" +
            "אם הוא עדיין לא קיים, ההתקנה יוצרת אותו.");
        Tip(_sqlUser,
            "משתמש של SQL Server (לא של Windows), למשל sa.\n" +
            "האפליקציות יתחברו איתו. ליצירת מסד חדש הוא צריך הרשאת מנהל בשרת.");
        Tip(_sqlPassword,
            "הסיסמה של משתמש ה-SQL. היא נשמרת מוצפנת.");
        Tip(_useExistingPassword,
            "לוקח את הסיסמה מההתקנה הקודמת, בלי להקליד אותה שוב.\n" +
            "עובד רק אם המערכת כבר הותקנה במחשב הזה.");
        Tip(_showPassword,
            "מציג את הסיסמה שהוקלדה, כדי לבדוק שאין בה טעות.");
        Tip(_testDatabase,
            "בודק שהשרת, המשתמש והסיסמה נכונים.\n" +
            "לא משנה ולא מתקין דבר. כדאי ללחוץ לפני ההתקנה.");
        Tip(_migrateDatabase,
            "רק מסד הנתונים, בלי להתקין אפליקציות:\n" +
            "יוצר אותו אם חסר, או מוסיף לו את העדכונים החדשים.\n" +
            "ההתקנה הרגילה עושה זאת לבד.");
        Tip(_resetAdmin,
            "רק כשאף אחד לא מצליח להיכנס למערכת:\n" +
            "מחזיר את המשתמש admin עם הסיסמה admin.\n" +
            "חובה להחליף את הסיסמה מיד אחרי הכניסה.");
        Tip(_port,
            "המספר שבסוף כתובת האתר, למשל 5000.\n" +
            "משנים רק אם תוכנה אחרת במחשב כבר משתמשת בו.\n" +
            "המתקין פותח אותו בחומת האש של Windows.");
        Tip(_managerProfile,
            "התיקייה האישית של המנהל ב-Windows, למשל C:\\Users\\name.\n" +
            "בתוכה נוצרות תיקיות הייבוא והדוחות.\n" +
            "אם מתקין מישהו אחר — לבחור את התיקייה של המנהל, לא את שלו.");
        Tip(_installDesktop,
            "אפליקציית ההנחות למחשב של המנהל.\n" +
            "בלי סימון היא לא תותקן ולא תעודכן.");
        Tip(_desktopSource,
            "התיקייה desktop שבתוך חבילת ההתקנה.\n" +
            "מתמלאת לבד; בדרך כלל אין צורך לשנות.");
        Tip(_desktopTarget,
            "לכאן תותקן אפליקציית ההנחות.\n" +
            "מומלץ להשאיר את ברירת המחדל.");
        Tip(_installYbd,
            "אפליקציית הגביה למחשב של המנהל.\n" +
            "בלי סימון היא לא תותקן ולא תעודכן.");
        Tip(_ybdSource,
            "התיקייה ybd שבתוך חבילת ההתקנה.\n" +
            "מתמלאת לבד; בדרך כלל אין צורך לשנות.");
        Tip(_ybdTarget,
            "לכאן תותקן אפליקציית הגביה.\n" +
            "מומלץ להשאיר את ברירת המחדל.");
        Tip(_createYbdTasks,
            "הדוחות והייבוא ירוצו לבד בשעות קבועות, גם כשאף אחד לא מחובר.\n" +
            "המחשב צריך להיות דלוק. בעדכון גרסה המשימות הקיימות נשארות.");
        Tip(_taskAccount,
            "החשבון שבו ירוצו המשימות המתוזמנות.\n" +
            "מומלץ להשאיר MonicipalYBD-Runner: המתקין יוצר אותו לבד,\n" +
            "והמשימות ימשיכו לרוץ גם כשהמנהל מתחלף.");
        Tip(_taskPassword,
            "להשאיר ריק עבור MonicipalYBD-Runner.\n" +
            "רק אם נבחר חשבון אחר — סיסמת ה-Windows שלו.");
        Tip(_fingerprint,
            "המספר המזהה של המחשב הזה. הרישיון נוצר לפיו,\n" +
            "ולכן רישיון של מחשב אחר לא יעבוד כאן.");
        Tip(_copyFingerprint,
            "מעתיק את טביעת האצבע, כדי לשלוח אותה לספק.");
        Tip(_loadLicense,
            "בוחרים את קובץ ה-golic שהתקבל מהספק, והוא מותקן מיד.\n" +
            "אפשר לפני ההתקנה או אחריה, וגם לחידוש רישיון.");
        Tip(_licenseStatus,
            "מצב הרישיון של כל אפליקציה במחשב הזה.");
        Tip(_install,
            "מתחיל את ההתקנה או את עדכון הגרסה, לפי הבחירה למעלה.\n" +
            "לפני הלחיצה יש לסגור את האפליקציות בכל המחשבים.");
    }

    private void UpdateTaskFields()
    {
        bool on = _installYbd.Checked && _createYbdTasks.Checked && !_updateOnly.Checked;
        _taskAccount.Enabled = on;
        _taskPassword.Enabled = on;
    }

    private static void AddSection(TableLayoutPanel grid, string title)
    {
        var label = new Label
        {
            Text = title,
            AutoSize = true,
            Font = new Font("Tahoma", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(42, 82, 152),
            Margin = new Padding(0, 10, 0, 4),
        };

        grid.Controls.Add(label, 0, grid.RowCount);
        grid.SetColumnSpan(label, 3);
        grid.RowCount++;
    }

    private void AddRow(TableLayoutPanel grid, string caption, Control box, bool browse = false)
    {
        int row = grid.RowCount;

        var label = new Label
        {
            Text = caption,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Height = 26,
        };
        grid.Controls.Add(label, 0, row);
        _captions[box] = label;

        grid.Controls.Add(box, 1, row);

        if (browse && box is TextBox textBox)
        {
            var button = new Button { Text = "...", Width = 34, Height = 24, Dock = DockStyle.Fill };
            button.Click += (_, _) => PickFolder(textBox);
            _tip.SetToolTip(button, "בחירת תיקייה מהמחשב");
            grid.Controls.Add(button, 2, row);
        }

        grid.RowCount = row + 1;
    }

    private static void PickFolder(TextBox box)
    {
        using var dialog = new FolderBrowserDialog();

        if (Directory.Exists(box.Text)) dialog.SelectedPath = box.Text;
        if (dialog.ShowDialog() == DialogResult.OK) box.Text = dialog.SelectedPath;
    }

    /// <summary>
    /// Sensible starting values. The source folder is guessed from where this
    /// exe sits, since the published app is normally carried next to it.
    /// </summary>
    private string _migrationsFolder = "";

    private void FillDefaults()
    {
        // The install package is Setup\ + app\ + desktop\ + ybd\ side by side
        // (build_install_package.ps1), so every source is looked for there.
        string here = AppContext.BaseDirectory.TrimEnd('\\');
        string package = Path.GetDirectoryName(here) ?? here;
        string beside = Path.Combine(package, "app");
        string desktopBeside = Path.Combine(package, "desktop");
        string ybdBeside = Path.Combine(package, "ybd");

        // The database scripts travel in the package (build_install_package.ps1).
        _migrationsFolder = Path.Combine(package, "Database", "Migrations");

        _source.Text = Directory.Exists(beside) ? beside : @"C:\MunicipalDiscountWeb\app";
        _target.Text = @"C:\MunicipalDiscountWeb\app";

        _registryFolder.Text = @"C:\MunicipalDiscount\SecureData\FamilyRegistry";
        _registryFile.Text = "YOSSI-APP-DATA.xlsx";

        // What is actually installed here, rather than a guess. The first one
        // is selected; a machine with several instances shows them all.
        var instances = SqlInstances.Detect();
        foreach (string instance in instances)
            _sqlServer.Items.Add(instance);

        _sqlServer.Text = instances.Count > 0 ? instances[0] : Environment.MachineName;
        _sqlDatabase.Text = "MunicipalDiscount";
        _sqlUser.Text = "sa";

        _port.Text = "5000";

        // Whoever runs the installer - normally the manager themself. Another
        // administrator installing for them points it at the manager's profile.
        _managerProfile.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        _desktopSource.Text = Directory.Exists(desktopBeside) ? desktopBeside : @"C:\MunicipalDiscount\app";
        _desktopTarget.Text = @"C:\MunicipalDiscount\app";

        _ybdSource.Text = Directory.Exists(ybdBeside) ? ybdBeside : @"C:\MonicipalYBD\app";
        _ybdTarget.Text = @"C:\MonicipalYBD\app";

        // A dedicated account the installer creates (YbdRunnerAccount), not the
        // manager's own: the PC stays when the manager leaves, the account must
        // too. A personal account can still be typed in (then with its password).
        _taskAccount.Text = YbdRunnerAccount.Name;

        // GoSupportLicense.exe travels in package\license (build_install_package.ps1).
        _licenseSourceFolder = Path.Combine(package, "license");
        try { _fingerprint.Text = GoSupport.Licensing.LicenseService.CurrentFingerprint; }
        catch (Exception ex) { _fingerprint.Text = ""; _licenseStatus.Text = "לא ניתן לחשב טביעת אצבע: " + ex.Message; return; }
        ShowLicenseStatus();
    }

    // What the license on this server says today, one line per app.
    private void ShowLicenseStatus()
    {
        try
        {
            var apps = GoSupport.Licensing.LicensedApp.All
                .Select(app => (Name: GoSupport.Licensing.LicensedApp.HebrewName(app),
                                GoSupport.Licensing.LicenseService.Check(app).Message)).ToList();
            // The same message for all of them (a new computer: no license) is said once.
            _licenseStatus.Text = apps.Select(a => a.Message).Distinct().Count() == 1
                ? apps[0].Message
                : string.Join("\n", apps.Select(a => $"{a.Name}: {a.Message}"));
        }
        catch (Exception ex) { _licenseStatus.Text = "בדיקת הרישיון נכשלה: " + ex.Message; }
    }

    private void OnCopyFingerprintClick(object? sender, EventArgs e)
    {
        if (_fingerprint.Text.Length == 0) return;
        try { Clipboard.SetText(_fingerprint.Text); } catch { return; }
        MessageBox.Show(this, $"טביעת האצבע הועתקה:\n{_fingerprint.Text}\n\nשלחו אותה לספק לקבלת רישיון.",
            "רישיון", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // The installer runs elevated, so it installs the file itself (same as a
    // double-click on the .golic file once the association is registered).
    private void OnLoadLicenseClick(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "בחירת קובץ רישיון",
            Filter = "קובץ רישיון (*.golic)|*.golic",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            GoSupport.Licensing.LicenseService.PrepareStorage();
            var doc = GoSupport.Licensing.LicenseService.Apply(dialog.FileName);
            ShowLicenseStatus();
            MessageBox.Show(this, $"הרישיון הותקן בהצלחה.\nרשות: {doc.Municipality}\n\n{_licenseStatus.Text}",
                "רישיון", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "הרישיון לא הותקן.\n\n" + ex.Message, "רישיון",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ── running it ────────────────────────────────────────────────────────

    private async void OnInstallClick(object? sender, EventArgs e)
    {
        if (!Validate(out InstallOptions options)) return;

        // An open app locks its files and uses the database the scripts change.
        // Asked here, where the operator can close it and carry on.
        for (var running = Installer.RunningApps(); running.Count > 0; running = Installer.RunningApps())
        {
            if (MessageBox.Show(this,
                    "האפליקציות האלה פתוחות כעת במחשב (גם אצל משתמש אחר המחובר אליו):\n\n  " +
                    string.Join("\n  ", running) +
                    "\n\nיש לסגור אותן ואז ללחוץ \"נסה שוב\". משימה מתוזמנת שרצה — להמתין לסיומה.",
                    "יש לסגור אפליקציות", MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry)
                return;
        }

        _log.Clear();
        _logHost.Height = LogHeightRunning;
        _install.Enabled = false;
        Cursor = Cursors.WaitCursor;

        try
        {
            var installer = new Installer(Log, Step);
            await Task.Run(() => installer.Run(options));

            if (options.UpdateOnly)
                MessageBox.Show(this,
                    $"העדכון הושלם — {Installer.PackageVersionDisplay}.\n\n" +
                    "אפשר לפתוח את האפליקציות. הגרסה מופיעה בכותרת החלון ובתחתית האתר.",
                    "הצלחה", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(this,
                    $"ההתקנה הושלמה.\n\nכתובת לעובדים:\n{Installer.SiteAddress(options)}\n\n" +
                    $"קיצור דרך להעתקה לשולחן העבודה של כל עובד:\n{Installer.WorkerShortcutPath(options)}\n\n" +
                    $"טביעת האצבע של השרת (שלחו לספק לקבלת רישיון):\n{_fingerprint.Text}",
                    "הצלחה", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ShowLicenseStatus();
        }
        catch (Exception ex)
        {
            Log("");
            Log("שגיאה: " + ex.Message);
            Step("ההתקנה נעצרה");

            MessageBox.Show(this, ex.Message, "שגיאה בהתקנה",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _install.Enabled = true;
            Cursor = Cursors.Default;
        }
    }

    /// <summary>
    /// The database part on its own (DatabaseMigrator) — no app is installed.
    /// Same step the full install runs first.
    /// </summary>
    private async void OnMigrateDatabaseClick(object? sender, EventArgs e)
    {
        if (!ReadDatabaseFields(out string server, out string database, out string user, out string password))
            return;

        _log.Clear();
        _logHost.Height = LogHeightRunning;
        SetDatabaseButtons(false);
        Cursor = Cursors.WaitCursor;
        try
        {
            Step("יצירה / עדכון של מסד הנתונים");
            var r = await Task.Run(() => new DatabaseMigrator(Log)
                .Run(server, database, user, password, _migrationsFolder, Installer.PackageVersion));

            string what = r.Created ? "מסד הנתונים נוצר ונבנה במלואו."
                        : r.Applied.Count > 0 ? $"הורצו {r.Applied.Count} סקריפטים חדשים."
                        : "מסד הנתונים כבר מעודכן.";
            MessageBox.Show(this, $"{what}\n\nמסד הנתונים שלם ותואם לגרסה {Installer.PackageVersionDisplay}.",
                "מסד נתונים", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            Log("שגיאה: " + ex.Message);
            MessageBox.Show(this, Installer.ExplainSqlError(ex, server, database), "מסד נתונים",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            Log("שגיאה: " + ex.Message);
            MessageBox.Show(this, ex.Message, "מסד נתונים", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetDatabaseButtons(true);
            Cursor = Cursors.Default;
        }
    }

    private void OnResetAdminClick(object? sender, EventArgs e)
    {
        if (!ReadDatabaseFields(out string server, out string database, out string user, out string password))
            return;

        if (MessageBox.Show(this,
                "המשתמש admin יוגדר עם הסיסמה admin, כפעיל וכמנהל מערכת.\n" +
                "(אם הוא לא קיים — ייווצר.) יש להחליף את הסיסמה מיד אחרי הכניסה.\n\nלהמשיך?",
                "איפוס משתמש admin", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        try
        {
            bool created = Installer.ResetAdmin(Installer.ConnectionStringFor(server, database, user, password));
            MessageBox.Show(this,
                (created ? "המשתמש admin נוצר." : "המשתמש admin אופס.") +
                "\n\nכניסה: admin / admin — ויש להחליף סיסמה ב\"משתמשים והרשאות\".",
                "איפוס משתמש admin", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            MessageBox.Show(this, Installer.ExplainSqlError(ex, server, database), "איפוס משתמש admin",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // The database fields as typed (password from the box or the saved file).
    private bool ReadDatabaseFields(out string server, out string database, out string user, out string password)
    {
        server = _sqlServer.Text.Trim();
        database = _sqlDatabase.Text.Trim();
        user = _sqlUser.Text.Trim();
        password = "";
        try
        {
            password = CurrentPassword();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "סיסמה", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        string? missing = MissingDatabaseField(server, database, user, password);
        if (missing is not null)
        {
            Refuse($"חסר נתון: {missing}");
            return false;
        }
        return true;
    }

    private void SetDatabaseButtons(bool enabled)
    {
        _testDatabase.Enabled = enabled;
        _migrateDatabase.Enabled = enabled;
        _resetAdmin.Enabled = enabled;
        _install.Enabled = enabled;
    }

    /// <summary>
    /// Opens the database with what is on screen and reports what it found.
    /// Nothing is written and nothing is installed.
    /// </summary>
    private void OnTestDatabaseClick(object? sender, EventArgs e)
    {
        string server = _sqlServer.Text.Trim();
        string database = _sqlDatabase.Text.Trim();
        string user = _sqlUser.Text.Trim();

        string password;
        try
        {
            password = CurrentPassword();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "סיסמה", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? missing = MissingDatabaseField(server, database, user, password);
        if (missing is not null)
        {
            Refuse($"חסר נתון: {missing}");
            return;
        }

        Cursor = Cursors.WaitCursor;
        try
        {
            string connectionString =
                $"Server={server};Database={database};User Id={user};" +
                $"Password={password};Encrypt=False;Trust Server Certificate=True";

            int users = Installer.CountUsers(connectionString);

            MessageBox.Show(this,
                $"החיבור הצליח.\n\nמסד נתונים: {database}\nמשתמשים בטבלת tbUsers: {users}",
                "בדיקת חיבור", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 4060)
        {
            // The login worked; only the database is missing - on a new
            // municipality that's expected: the install creates it.
            MessageBox.Show(this,
                $"החיבור לשרת הצליח.\n\nמסד הנתונים '{database}' עדיין לא קיים — ההתקנה תיצור אותו במלואו.",
                "בדיקת חיבור", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            MessageBox.Show(this, Installer.ExplainSqlError(ex, server, database), "החיבור נכשל",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "החיבור נכשל",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private bool Validate(out InstallOptions options)
    {
        options = new InstallOptions
        {
            SourceFolder = _source.Text.Trim(),
            TargetFolder = _target.Text.Trim(),
            RegistryFolder = _registryFolder.Text.Trim(),
            RegistryFileName = _registryFile.Text.Trim(),
            RegistryReaderAccount = _registryReader.Text.Trim(),
            RegistryWriterAccount = _registryWriter.Text.Trim(),
            SqlServer = _sqlServer.Text.Trim(),
            SqlDatabase = _sqlDatabase.Text.Trim(),
            SqlUser = _sqlUser.Text.Trim(),
            SqlPassword = _useExistingPassword.Checked ? "" : _sqlPassword.Text,
            UseExistingPassword = _useExistingPassword.Checked,
            MigrationsFolder = _migrationsFolder,
            ManagerProfileFolder = _managerProfile.Text.Trim().TrimEnd('\\'),
            InstallDesktop = _installDesktop.Checked,
            DesktopSourceFolder = _desktopSource.Text.Trim(),
            DesktopTargetFolder = _desktopTarget.Text.Trim(),
            InstallYbd = _installYbd.Checked,
            YbdSourceFolder = _ybdSource.Text.Trim(),
            YbdTargetFolder = _ybdTarget.Text.Trim(),
            CreateYbdTasks = _installYbd.Checked && _createYbdTasks.Checked && !_updateOnly.Checked,
            UpdateOnly = _updateOnly.Checked,
            TaskAccount = _taskAccount.Text.Trim(),
            TaskPassword = _taskPassword.Text,
            LicenseSourceFolder = _licenseSourceFolder,
        };

        if (options.SourceFolder.Length == 0 || options.TargetFolder.Length == 0)
            return Refuse("יש להזין תיקיית מקור ותיקיית התקנה");

        if (options.RegistryFolder.Length == 0 || options.RegistryFileName.Length == 0)
            return Refuse("יש להזין תיקייה ושם קובץ לרישום אוכלוסין");

        // A mistyped account is caught here, before the install stops the
        // service and copies files, not halfway through it.
        if (!options.UpdateOnly)
        {
            foreach (var (account, caption) in new[]
                     {
                         (options.RegistryWriterAccount, "חשבון לעדכון הקובץ"),
                         (options.RegistryReaderAccount, "חשבון קריאה נוסף"),
                     })
            {
                if (account.Length == 0) continue;
                try { new System.Security.Principal.NTAccount(account).Translate(typeof(System.Security.Principal.SecurityIdentifier)); }
                catch
                {
                    return Refuse($"{caption}: לא נמצא חשבון בשם '{account}'.\n" +
                                  "יש להזין שם משתמש או קבוצה קיימים (למשל DOMAIN\\IT-Registry או COMPUTER\\User), או להשאיר ריק.");
                }
            }
        }

        // With the stored password, the install reads it itself - but it is
        // checked here, so a file that cannot be read is caught before the
        // install starts creating folders and services.
        if (options.UseExistingPassword)
        {
            try
            {
                Installer.ReadExistingPassword(options.TargetFolder);
            }
            catch (Exception ex)
            {
                return Refuse(ex.Message);
            }
        }

        string? missingDatabaseField = MissingDatabaseField(
            options.SqlServer, options.SqlDatabase, options.SqlUser,
            options.UseExistingPassword ? "stored" : options.SqlPassword);

        if (missingDatabaseField is not null)
            return Refuse($"חסר נתון: {missingDatabaseField}");

        if (!int.TryParse(_port.Text.Trim(), out int port) || port < 1 || port > 65535)
            return Refuse("פורט חייב להיות מספר בין 1 ל-65535");

        options.Port = port;

        if (options.ManagerProfileFolder.Length == 0 || !Directory.Exists(options.ManagerProfileFolder))
            return Refuse("יש להזין את תיקיית המשתמש של המנהל (למשל C:\\Users\\שם) — תיקייה קיימת");

        if (options.InstallDesktop &&
            (options.DesktopSourceFolder.Length == 0 || options.DesktopTargetFolder.Length == 0))
        {
            return Refuse("יש להזין תיקיות לאפליקציית שולחן העבודה, או לבטל את הסימון");
        }

        if (options.InstallYbd &&
            (options.YbdSourceFolder.Length == 0 || options.YbdTargetFolder.Length == 0))
        {
            return Refuse("יש להזין תיקיות לאפליקציית הגביה, או לבטל את הסימון");
        }

        // The dedicated account gets its password from the installer; any other
        // account needs its own.
        if (options.CreateYbdTasks && !YbdRunnerAccount.IsDedicated(options.TaskAccount) &&
            options.TaskPassword.Length == 0)
        {
            return Refuse($"לחשבון {options.TaskAccount} יש להזין סיסמה " +
                          $"(או להשאיר {YbdRunnerAccount.Name} — חשבון ייעודי שההתקנה יוצרת, ללא סיסמה)");
        }

        return true;
    }

    /// <summary>
    /// Which database field is empty, by the name printed beside it - "the
    /// details are incomplete" left the operator hunting for which one.
    /// </summary>
    private static string? MissingDatabaseField(
        string server, string database, string user, string password) =>
        server.Length == 0   ? "שרת SQL"
        : database.Length == 0 ? "מסד נתונים"
        : user.Length == 0     ? "משתמש"
        : password.Length == 0 ? "סיסמה"
        : null;

    /// <summary>The typed password, or the stored one when that is the choice.</summary>
    private string CurrentPassword() =>
        _useExistingPassword.Checked
            ? Installer.ReadExistingPassword(_target.Text.Trim())
            : _sqlPassword.Text;

    private bool Refuse(string message)
    {
        MessageBox.Show(this, message, "חסר נתון", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }

    // The installer runs on a worker thread; both of these are called from it.
    private void Log(string line) =>
        BeginInvoke(() => _log.AppendText(line + Environment.NewLine));

    private void Step(string name) =>
        BeginInvoke(() =>
        {
            _stepLabel.Text = name;
            _log.AppendText("── " + name + " ──" + Environment.NewLine);
        });
}
