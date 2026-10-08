using MunicipalDiscountWeb.Setup;

// Applies the numbered database scripts to one database, exactly as the
// installer's "יצירה / עדכון מסד נתונים" does (DatabaseMigrator): creates the
// database if missing, baselines a database from before versioning, runs the
// pending scripts (one transaction each), verifies the result.
//
//   MunicipalDiscountWeb.DbTool --server <server> --database <db> --migrations <folder>
//                               [--user <sql user> --password <pwd>]   (default: Windows login)
//
// Exit code 0 = database up to date and complete; 1 = failed (nothing half-done).
static class Program
{
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        string? Arg(string name)
        {
            // The LAST occurrence wins, so extra arguments override the defaults.
            int i = Array.FindLastIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        string? server = Arg("--server"), database = Arg("--database"), migrations = Arg("--migrations");
        if (server == null || database == null || migrations == null)
        {
            Console.WriteLine("Usage: --server <server> --database <db> --migrations <folder> [--user <u> --password <p>]");
            return 1;
        }

        try
        {
            Console.WriteLine($"Database {database} on {server}");
            Console.WriteLine($"Scripts: {migrations}");
            var r = new DatabaseMigrator(s => Console.WriteLine("  " + s))
                .Run(server, database, Arg("--user") ?? "", Arg("--password") ?? "", migrations, null);
            Console.WriteLine(r.Applied.Count == 0
                ? "Done: nothing new to apply."
                : $"Done: applied {string.Join(", ", r.Applied)}.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAILED: " + ex.Message);
            return 1;
        }
    }
}
