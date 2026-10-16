using Microsoft.Data.SqlClient;

namespace MunicipalDiscountWeb.Setup;

/// <summary>
/// Gives SQL Server a fixed memory range on the computer it shares with the
/// manager's other programs (found 2026-10-10 on the development PC: with the
/// default "up to all the RAM" and no minimum, SQL Server was squeezed to ~300 MB
/// and report queries waited up to 2 minutes for a memory grant — the screens
/// froze). Only when SQL Server is on this computer, the login may change server
/// settings, and nobody set a limit yet (the maximum is still at least the whole
/// RAM): a DBA's own setting is never overwritten.
///   max = half the RAM, between 1 GB and 4 GB;  min = half of max, at most 1 GB.
/// </summary>
internal static class SqlServerMemory
{
    public static void Configure(string connectionString, Action<string> log)
    {
        using var conn = new SqlConnection(connectionString);
        conn.Open();

        int Scalar(string sql)
        {
            using var cmd = new SqlCommand(sql, conn);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        if (Scalar("SELECT IS_SRVROLEMEMBER('sysadmin');") != 1) return;
        using (var m = new SqlCommand("SELECT CAST(SERVERPROPERTY('ComputerNamePhysicalNetBIOS') AS NVARCHAR(128));", conn))
            if (!string.Equals(m.ExecuteScalar() as string, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                return;

        int ramMb = Scalar("SELECT CAST(total_physical_memory_kb / 1024 AS INT) FROM sys.dm_os_sys_memory;");
        int currentMax = Scalar("SELECT CAST(value_in_use AS INT) FROM sys.configurations WHERE name = 'max server memory (MB)';");
        if (currentMax < ramMb)
        {
            log($"זיכרון SQL Server כבר מוגבל ל-{currentMax} MB — לא שונה");
            return;
        }

        int max = Math.Clamp(ramMb / 2, 1024, 4096);
        int min = Math.Min(1024, max / 2);
        using (var cmd = new SqlCommand(
            "EXEC sp_configure 'show advanced options', 1; RECONFIGURE; " +
            $"EXEC sp_configure 'min server memory (MB)', {min}; " +
            $"EXEC sp_configure 'max server memory (MB)', {max}; RECONFIGURE;", conn))
            cmd.ExecuteNonQuery();
        log($"זיכרון SQL Server: {min}–{max} MB (מתוך {ramMb} MB במחשב)");
    }
}
