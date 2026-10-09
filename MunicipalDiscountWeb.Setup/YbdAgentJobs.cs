using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Data.SqlClient;

namespace MunicipalDiscountWeb.Setup;

/// <summary>
/// The collection app's scheduled runs as SQL Server Agent jobs, used instead
/// of Windows tasks when the SQL Server edition has an Agent (Standard,
/// Enterprise, Developer) — agreed with the user, 2026-10-08. Express has no
/// Agent and keeps the Windows tasks (Installer.CreateYbdTasks).
///
/// Mirrors MonicipalYBD's AgentJobManager, which manages the same objects from
/// the app's scheduled-tasks screen afterwards: the credential
/// <see cref="CredentialName"/> holds the manager's Windows account, the proxy
/// <see cref="ProxyName"/> runs the CmdExec steps as that account. Keep the
/// names in sync with the app.
/// </summary>
internal static class YbdAgentJobs
{
    public const string CredentialName = "MonicipalYBD_Runner";
    public const string ProxyName = "MonicipalYBD";

    /// <summary>
    /// The Agent can run the app: every edition except Express (4) and Azure
    /// SQL Database (5), AND SQL Server is on this computer — an Agent job runs
    /// programs on the SQL Server machine, where the app has to be installed.
    /// </summary>
    public static bool ServerHasAgent(string connectionString)
    {
        int edition = Convert.ToInt32(Scalar(connectionString,
            "SELECT CAST(SERVERPROPERTY('EngineEdition') AS INT);"));
        string? machine = Scalar(connectionString,
            "SELECT CAST(SERVERPROPERTY('ComputerNamePhysicalNetBIOS') AS NVARCHAR(128));") as string;
        return edition != 4 && edition != 5
               && string.Equals(machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Creates (or updates) the credential, the proxy and one job per task.
    /// Re-running is safe: an existing job keeps its history and gets the
    /// current command and schedule.
    /// </summary>
    public static void Create(string connectionString, string exe, string account, string password,
                              IEnumerable<(string Name, string Flag, string Time, string? Days)> tasks,
                              Action<string> log)
    {
        if (Convert.ToInt32(Scalar(connectionString, "SELECT IS_SRVROLEMEMBER('sysadmin');")) != 1)
            throw new InvalidOperationException(
                "משתמש SQL שהוזן אינו מנהל השרת (sysadmin), ולכן אינו יכול ליצור משימות ב-SQL Server Agent.\n" +
                "יש להתקין עם משתמש sa או עם משתמש Windows שהוא מנהל השרת.");

        EnsureAgentRunning(connectionString, log);
        EnsureBatchLogon(account, password, log);

        static string Lit(string s) => "N'" + s.Replace("'", "''") + "'";
        string secret = "IDENTITY = " + Lit(account) + ", SECRET = " + Lit(password);
        Execute(connectionString, $@"
            IF EXISTS (SELECT 1 FROM sys.credentials WHERE name = N'{CredentialName}')
                EXEC (N'ALTER CREDENTIAL [{CredentialName}] WITH ' + {Lit(secret)});
            ELSE
                EXEC (N'CREATE CREDENTIAL [{CredentialName}] WITH ' + {Lit(secret)});

            IF NOT EXISTS (SELECT 1 FROM msdb.dbo.sysproxies WHERE name = N'{ProxyName}')
                EXEC msdb.dbo.sp_add_proxy @proxy_name = N'{ProxyName}',
                     @credential_name = N'{CredentialName}', @enabled = 1,
                     @description = N'MonicipalYBD scheduled runs (the manager''s Windows account)';

            IF NOT EXISTS (SELECT 1 FROM msdb.dbo.sysproxysubsystem ps
                           JOIN msdb.dbo.sysproxies p ON p.proxy_id = ps.proxy_id
                           WHERE p.name = N'{ProxyName}' AND ps.subsystem_id = 3)
                EXEC msdb.dbo.sp_grant_proxy_to_subsystem @proxy_name = N'{ProxyName}', @subsystem_id = 3;");

        foreach (var (name, flag, time, days) in tasks)
        {
            var t = TimeSpan.Parse(time);
            int start = t.Hours * 10000 + t.Minutes * 100;
            // Daily (4), or weekly (8) on Sunday — the only weekly run is the backup.
            int freqType = days == null ? 4 : 8;
            int recurrence = days == null ? 0 : 1;
            Execute(connectionString, $@"
                DECLARE @jid UNIQUEIDENTIFIER = (SELECT job_id FROM msdb.dbo.sysjobs WHERE name = @name);
                IF @jid IS NULL
                BEGIN
                    DECLARE @owner SYSNAME = SUSER_SNAME(0x01);   -- sa, whatever it is called
                    EXEC msdb.dbo.sp_add_job @job_name = @name, @enabled = 1, @description = @flag,
                         @owner_login_name = @owner, @job_id = @jid OUTPUT;
                    EXEC msdb.dbo.sp_add_jobstep @job_id = @jid, @step_id = 1, @step_name = N'run',
                         @subsystem = N'CmdExec', @command = @cmd, @proxy_name = N'{ProxyName}',
                         @cmdexec_success_code = 0, @on_success_action = 1, @on_fail_action = 2;
                    EXEC msdb.dbo.sp_add_jobschedule @job_id = @jid, @name = @name, @enabled = 1,
                         @freq_type = @ft, @freq_interval = 1, @freq_recurrence_factor = @rf,
                         @active_start_time = @t;
                    EXEC msdb.dbo.sp_add_jobserver @job_id = @jid, @server_name = N'(local)';
                END
                ELSE
                BEGIN
                    EXEC msdb.dbo.sp_update_jobstep @job_id = @jid, @step_id = 1,
                         @command = @cmd, @proxy_name = N'{ProxyName}';
                    DECLARE @sid INT = (SELECT TOP 1 schedule_id FROM msdb.dbo.sysjobschedules
                                        WHERE job_id = @jid ORDER BY schedule_id);
                    IF @sid IS NULL
                        EXEC msdb.dbo.sp_add_jobschedule @job_id = @jid, @name = @name, @enabled = 1,
                             @freq_type = @ft, @freq_interval = 1, @freq_recurrence_factor = @rf,
                             @active_start_time = @t;
                    ELSE
                        EXEC msdb.dbo.sp_update_schedule @schedule_id = @sid, @freq_type = @ft,
                             @freq_interval = 1, @freq_recurrence_factor = @rf, @active_start_time = @t;
                END",
                ("@name", name), ("@flag", flag), ("@cmd", $"\"{exe}\" {flag}"), ("@t", start),
                ("@ft", freqType), ("@rf", recurrence));
            log($"{time}  {name}{(days == null ? "" : " (שבועי, יום ראשון)")}");
        }

        // The catch-up job (MonicipalYBD's CatchUp): each time SQL Server Agent
        // starts — i.e. the computer starts — it runs the jobs missed while the
        // computer was off. Agent does not do that by itself.
        Execute(connectionString, $@"
            IF NOT EXISTS (SELECT 1 FROM msdb.dbo.sysjobs WHERE name = @name)
            BEGIN
                DECLARE @jid UNIQUEIDENTIFIER;
                DECLARE @owner SYSNAME = SUSER_SNAME(0x01);
                EXEC msdb.dbo.sp_add_job @job_name = @name, @enabled = 1,
                     @description = N'--catch-up: runs the jobs missed while the computer was off',
                     @owner_login_name = @owner, @job_id = @jid OUTPUT;
                EXEC msdb.dbo.sp_add_jobstep @job_id = @jid, @step_id = 1, @step_name = N'run',
                     @subsystem = N'CmdExec', @command = @cmd, @proxy_name = N'{ProxyName}',
                     @cmdexec_success_code = 0, @on_success_action = 1, @on_fail_action = 2;
                EXEC msdb.dbo.sp_add_jobschedule @job_id = @jid, @name = @name, @enabled = 1,
                     @freq_type = 64;   -- when SQL Server Agent starts
                EXEC msdb.dbo.sp_add_jobserver @job_id = @jid, @server_name = N'(local)';
            END
            ELSE
                EXEC msdb.dbo.sp_update_jobstep @job_name = @name, @step_id = 1,
                     @command = @cmd, @proxy_name = N'{ProxyName}';",
            ("@name", CatchUpJobName), ("@cmd", $"\"{exe}\" --catch-up"));
        log($"בהפעלת המחשב  {CatchUpJobName}");

        log($"המשימות ירוצו ב-SQL Server Agent בשם {account}, גם כשאיש אינו מחובר");
    }

    /// <summary>Same name as MonicipalYBD's CatchUp.JobName.</summary>
    public const string CatchUpJobName = "MonicipalYBD - השלמת ריצות";

    // ---- SQL Server Agent service ----------------------------------------

    // The Agent is installed with startup "manual" on some setups: set it to
    // start with Windows and start it now (the installer runs elevated, on the
    // SQL Server computer itself).
    private static void EnsureAgentRunning(string connectionString, Action<string> log)
    {
        string? status = Scalar(connectionString,
            "SELECT TOP 1 status_desc FROM sys.dm_server_services WHERE servicename LIKE N'SQL Server Agent%';") as string;
        if (string.Equals(status, "Running", StringComparison.OrdinalIgnoreCase)) return;

        string? instance = Scalar(connectionString, "SELECT CAST(SERVERPROPERTY('InstanceName') AS NVARCHAR(128));") as string;
        string service = string.IsNullOrEmpty(instance) ? "SQLSERVERAGENT" : $"SQLAgent${instance}";
        RunTool("sc.exe", $"config \"{service}\" start= auto");
        var (ok, output) = RunTool("net.exe", $"start \"{service}\"");
        if (!ok && !output.Contains("already been started", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"לא ניתן להפעיל את שירות SQL Server Agent ({service}).\n\n{output.Trim()}");
        log($"שירות SQL Server Agent הופעל ({service})");
    }

    private static (bool Ok, string Output) RunTool(string file, string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(file, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
        };
        using var p = System.Diagnostics.Process.Start(psi);
        if (p is null) return (false, "");
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode == 0, output);
    }

    // ---- the Windows account ----------------------------------------------

    /// <summary>
    /// SQL Server Agent logs the proxy on as a BATCH logon. Checks the account
    /// and password that way; when only the "Log on as a batch job" right is
    /// missing, grants it (the installer runs elevated) and checks again.
    /// </summary>
    private static void EnsureBatchLogon(string account, string password, Action<string> log)
    {
        int err = TryBatchLogon(account, password);
        if (err == 1385)
        {
            GrantBatchLogonRight(account);
            log($"ניתנה ל-{account} ההרשאה \"Log on as a batch job\"");
            err = TryBatchLogon(account, password);
        }
        if (err == 0) return;
        throw new InvalidOperationException(err switch
        {
            1326 => $"הסיסמה שהוזנה אינה נכונה עבור המשתמש {account}.",
            1331 => $"המשתמש {account} מושבת ב-Windows.",
            1909 => $"המשתמש {account} נעול ב-Windows.",
            1330 => $"פג תוקף הסיסמה של המשתמש {account}.",
            _ => $"Windows דחה את המשתמש {account} (קוד {err})."
        });
    }

    private static int TryBatchLogon(string account, string password)
    {
        SplitAccount(account, out string user, out string? domain);
        const int LOGON32_LOGON_BATCH = 4, LOGON32_PROVIDER_DEFAULT = 0;
        if (LogonUser(user, domain, password, LOGON32_LOGON_BATCH, LOGON32_PROVIDER_DEFAULT, out IntPtr token))
        {
            CloseHandle(token);
            return 0;
        }
        return Marshal.GetLastWin32Error();
    }

    private static void SplitAccount(string account, out string user, out string? domain)
    {
        account = account.Trim();
        int slash = account.IndexOf('\\');
        if (slash >= 0) { domain = account[..slash]; user = account[(slash + 1)..]; }
        else if (account.Contains('@')) { domain = null; user = account; }
        else { domain = "."; user = account; }
    }

    private static void GrantBatchLogonRight(string account)
    {
        string name = account.StartsWith(".\\") ? Environment.MachineName + account[1..] : account;
        var sid = (SecurityIdentifier)new NTAccount(name).Translate(typeof(SecurityIdentifier));
        byte[] sidBytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(sidBytes, 0);

        var attrs = new LSA_OBJECT_ATTRIBUTES { Length = Marshal.SizeOf<LSA_OBJECT_ATTRIBUTES>() };
        const uint POLICY_CREATE_ACCOUNT = 0x10, POLICY_LOOKUP_NAMES = 0x800;
        uint status = LsaOpenPolicy(IntPtr.Zero, ref attrs, POLICY_CREATE_ACCOUNT | POLICY_LOOKUP_NAMES, out IntPtr policy);
        if (status != 0)
            throw new InvalidOperationException($"לא ניתן לפתוח את מדיניות האבטחה של Windows (קוד {LsaNtStatusToWinError(status)}).");
        IntPtr buffer = IntPtr.Zero;
        try
        {
            const string right = "SeBatchLogonRight";
            buffer = Marshal.StringToHGlobalUni(right);
            var rights = new[] { new LSA_UNICODE_STRING
            {
                Buffer = buffer,
                Length = (ushort)(right.Length * 2),
                MaximumLength = (ushort)((right.Length + 1) * 2),
            } };
            status = LsaAddAccountRights(policy, sidBytes, rights, 1);
            if (status != 0)
                throw new InvalidOperationException(
                    $"לא ניתן לתת ל-{account} את ההרשאה \"Log on as a batch job\" (קוד {LsaNtStatusToWinError(status)}).");
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            LsaClose(policy);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LSA_UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LSA_OBJECT_ATTRIBUTES
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LogonUser(string user, string? domain, string password,
        int logonType, int logonProvider, out IntPtr token);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll")]
    private static extern uint LsaOpenPolicy(IntPtr systemName, ref LSA_OBJECT_ATTRIBUTES attributes,
        uint access, out IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern uint LsaAddAccountRights(IntPtr policy, byte[] sid,
        LSA_UNICODE_STRING[] rights, uint count);

    [DllImport("advapi32.dll")]
    private static extern uint LsaClose(IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern int LsaNtStatusToWinError(uint status);

    // ---- SQL ---------------------------------------------------------------

    private static object? Scalar(string cs, string sql)
    {
        using var conn = new SqlConnection(cs);
        conn.Open();
        using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 60 };
        var v = cmd.ExecuteScalar();
        return v == DBNull.Value ? null : v;
    }

    private static void Execute(string cs, string sql, params (string Name, object Value)[] p)
    {
        using var conn = new SqlConnection(cs);
        conn.Open();
        using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 120 };
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v);
        cmd.ExecuteNonQuery();
    }
}
