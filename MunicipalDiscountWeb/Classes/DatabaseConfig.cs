using System.Security.Cryptography;
using System.Text.Json;

namespace MunicipalDiscountWeb.Classes;

/// <summary>
/// Centralized database configuration for SQL Server connection.
/// Loads server, database, user and DPAPI-encrypted password from
/// appsettings.json next to the executable. The encrypted password
/// can only be decrypted on the machine that produced it via
/// MunicipalDiscount.SecretsSetup.exe.
///
/// Copy of the desktop app's DatabaseConfig, kept identical on purpose so
/// both apps read the same appsettings.json shape.
/// </summary>
public static class DatabaseConfig
{
    private static string? _connectionString;

    public static string ConnectionString =>
        _connectionString ??= LoadConnectionString();

    private static string LoadConnectionString()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"Configuration file not found: {path}. " +
                "Make sure appsettings.json exists and is set to " +
                "'Copy to Output Directory = Copy if newer'.");
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var cs = doc.RootElement.GetProperty("ConnectionString");

        string server            = cs.GetProperty("Server").GetString() ?? "";
        string database          = cs.GetProperty("Database").GetString() ?? "";
        string user              = cs.GetProperty("User").GetString() ?? "";
        string encryptedPassword = cs.GetProperty("EncryptedPassword").GetString() ?? "";
        string additionalOptions = cs.GetProperty("AdditionalOptions").GetString() ?? "";

        // Demo override: when the desktop shortcut launches the exe through the
        // tools\launch_demo.vbs wrapper, that wrapper sets MUNICIPAL_DB_NAME to
        // the demo database (YBD_Demo). Keeps the real appsettings untouched —
        // running the exe directly still goes to the production database.
        string? dbOverride = Environment.GetEnvironmentVariable("MUNICIPAL_DB_NAME");
        if (!string.IsNullOrWhiteSpace(dbOverride))
            database = dbOverride.Trim();

        if (string.IsNullOrEmpty(encryptedPassword))
        {
            throw new InvalidOperationException(
                "EncryptedPassword is empty in appsettings.json. " +
                "Run MunicipalDiscount.SecretsSetup.exe and paste the " +
                "generated value into the EncryptedPassword field.");
        }

        try
        {
            string password = SecretProtector.Decrypt(encryptedPassword);
            return $"Server={server};Database={database};User Id={user};" +
                   $"Password={password};{additionalOptions}";
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException(
                "Failed to decrypt database credentials on this machine. " +
                "The encrypted value was generated on a different machine. " +
                "Run MunicipalDiscount.SecretsSetup.exe here to reconfigure.");
        }
        catch (FormatException)
        {
            throw new InvalidOperationException(
                "EncryptedPassword in appsettings.json is not valid Base64. " +
                "Run MunicipalDiscount.SecretsSetup.exe to regenerate it.");
        }
    }
}
