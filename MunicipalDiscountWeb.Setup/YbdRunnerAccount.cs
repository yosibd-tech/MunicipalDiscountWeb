using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;

namespace MunicipalDiscountWeb.Setup;

/// <summary>
/// The dedicated local Windows account the collection app's scheduled runs use
/// (user's decision, 2026-10-09): the manager's PC stays when the manager
/// leaves, but a personal account is usually disabled then — and every job
/// would silently stop. This account belongs to no person:
///   - created (or its password reset) at every install, with a long random
///     password nobody needs to know — the installer hands it straight to the
///     Windows tasks / SQL Server Agent credential;
///   - its password never expires, so the jobs never fail for that reason;
///   - hidden from the Windows sign-in screen;
///   - given exactly the folder access the runs need.
/// </summary>
internal static class YbdRunnerAccount
{
    public const string Name = "MonicipalYBD-Runner";

    /// <summary>The operator left the account field empty or named this account.</summary>
    public static bool IsDedicated(string account)
    {
        string a = account.Trim();
        int slash = a.IndexOf('\\');
        if (slash >= 0) a = a[(slash + 1)..];
        return a.Length == 0 || a.Equals(Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Creates the account, or resets its password when it exists (an earlier
    /// install's password is unknown by design). Returns "MACHINE\name" and the
    /// new password.
    /// </summary>
    public static (string Account, string Password) Ensure(Action<string> log)
    {
        string password = NewPassword();
        bool exists = Run("net.exe", $"user {Name}").Ok;

        var (ok, output) = exists
            ? Run("net.exe", $"user {Name} \"{password}\"")
            : Run("net.exe", $"user {Name} \"{password}\" /add /passwordchg:no /expires:never " +
                             "/comment:\"MonicipalYBD scheduled runs (no person)\"");
        if (!ok)
            throw new InvalidOperationException($"לא ניתן ליצור את חשבון ההרצה {Name}.\n\n{output.Trim()}");

        // Password never expires — "net user" cannot set this one.
        Run("powershell.exe",
            $"-NoProfile -NonInteractive -Command \"Set-LocalUser -Name '{Name}' -PasswordNeverExpires $true\"");

        // Not on the sign-in screen: nobody logs in with it.
        using (var key = Registry.LocalMachine.CreateSubKey(
                   @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon\SpecialAccounts\UserList"))
            key.SetValue(Name, 0, RegistryValueKind.DWord);

        log(exists ? $"חשבון ההרצה {Name} קיים — הסיסמה שלו חודשה" : $"נוצר חשבון ההרצה {Name}");
        return ($"{Environment.MachineName}\\{Name}", password);
    }

    // 32 characters from letters, digits and "-_!" — safe inside the quoted
    // command lines above, and far beyond any password policy's length rule.
    private static string NewPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789-_!";
        var bytes = RandomNumberGenerator.GetBytes(32);
        var pw = new char[32];
        for (int i = 0; i < pw.Length; i++) pw[i] = chars[bytes[i] % chars.Length];
        // At least one of each kind, for complexity policies.
        pw[0] = 'Q'; pw[1] = 'k'; pw[2] = '7'; pw[3] = '!';
        return new string(pw);
    }

    /// <summary>Grants the account access to a folder (inherited by everything in it).</summary>
    public static void Grant(string account, string folder, FileSystemRights rights, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(folder)) return;
        Directory.CreateDirectory(folder);
        var sid = (SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier));
        var info = new DirectoryInfo(folder);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(sid, rights,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(acl);
        log($"הרשאה ל-{account} על {folder}");
    }

    private static (bool Ok, string Output) Run(string file, string args)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
        };
        using var p = Process.Start(psi);
        if (p is null) return (false, "");
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode == 0, output);
    }
}
