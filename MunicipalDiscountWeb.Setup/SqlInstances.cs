using Microsoft.Win32;

namespace MunicipalDiscountWeb.Setup;

/// <summary>
/// The SQL Server instances installed on this machine, read from the registry
/// key SQL Server itself maintains — so the operator picks a name that exists
/// instead of typing one from memory.
///
/// The default instance is registered as MSSQLSERVER and is addressed by the
/// machine name alone; every other instance is MACHINE\INSTANCE. Getting that
/// distinction wrong is the most common reason a fresh install cannot reach
/// its database.
/// </summary>
public static class SqlInstances
{
    private const string Key = @"SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL";

    public static List<string> Detect()
    {
        var found = new List<string>();

        // 64-bit and 32-bit views both, since a 32-bit SQL Server on a 64-bit
        // machine registers itself only under WOW6432Node.
        foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var instances = baseKey.OpenSubKey(Key);
                if (instances is null) continue;

                foreach (string name in instances.GetValueNames())
                {
                    string server = name.Equals("MSSQLSERVER", StringComparison.OrdinalIgnoreCase)
                        ? Environment.MachineName
                        : $@"{Environment.MachineName}\{name}";

                    if (!found.Contains(server, StringComparer.OrdinalIgnoreCase))
                        found.Add(server);
                }
            }
            catch (Exception)
            {
                // No permission, or no SQL Server here — the operator types it.
            }
        }

        return found;
    }
}
