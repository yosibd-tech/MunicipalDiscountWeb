using Microsoft.Data.SqlClient;
using MunicipalDiscountWeb.Classes;

namespace MunicipalDiscountWeb.Services;

/// <summary>
/// Reads the key/value rows from tbMainParameters, the same table the desktop
/// app's ManParameters uses. Values are cached for the process; call
/// <see cref="Reload"/> after editing them in ManParametersForm.
///
/// Falls back to appsettings.json when a key is missing, so the app still
/// runs on a machine where the parameter rows haven't been created yet.
/// </summary>
public class AppParameters
{
    private readonly IConfiguration _config;
    private readonly ILogger<AppParameters> _log;
    private Dictionary<string, string>? _cache;
    private readonly object _gate = new();

    public AppParameters(IConfiguration config, ILogger<AppParameters> log)
    {
        _config = config;
        _log = log;
    }

    public void Reload()
    {
        lock (_gate) _cache = null;
    }

    /// <summary>
    /// Returns the tbMainParameters value for <paramref name="key"/>, or the
    /// appsettings value at <paramref name="configFallbackPath"/>, or the default.
    /// </summary>
    public string Get(string key, string configFallbackPath, string defaultValue = "")
    {
        var map = Load();
        if (map.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v))
            return v;

        string? fromConfig = _config[configFallbackPath];
        return string.IsNullOrWhiteSpace(fromConfig) ? defaultValue : fromConfig;
    }

    public int GetInt(string key, string configFallbackPath, int defaultValue)
    {
        string raw = Get(key, configFallbackPath, "");
        return int.TryParse(raw, out int n) ? n : defaultValue;
    }

    private Dictionary<string, string> Load()
    {
        lock (_gate)
        {
            if (_cache is not null) return _cache;

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
                conn.Open();
                using var cmd = new SqlCommand("SELECT [Key], [Value] FROM tbMainParameters", conn);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string k = reader["Key"]?.ToString() ?? "";
                    if (k.Length > 0) map[k] = reader["Value"]?.ToString() ?? "";
                }
            }
            catch (Exception ex)
            {
                // The table may not exist on a fresh database — appsettings still works.
                _log.LogWarning(ex, "Could not read tbMainParameters; falling back to appsettings.");
            }

            _cache = map;
            return map;
        }
    }
}
