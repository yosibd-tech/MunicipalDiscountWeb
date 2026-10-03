using System.Net.Http.Headers;
using System.Text.Json;

namespace MunicipalDiscountWeb.Services;

/// <summary>
/// Where the population-registry workbook is read from.
///
/// The registry is מרשם אוכלוסין data and must not be copied to disk, so the
/// source hands back a Stream and says nothing about where it came from.
/// ClosedXML reads a Stream either way, which is what makes a cloud-only file
/// possible without touching the parsing in FamilyRegistryService.
/// </summary>
public interface IRegistryFileSource
{
    /// <summary>Opens the workbook for reading. The caller disposes it.</summary>
    Task<Stream> OpenAsync(string clientNumber, CancellationToken ct = default);

    /// <summary>Where the file was looked for, for error messages only.</summary>
    string Describe(string clientNumber);
}

/// <summary>
/// The original behaviour: a file on a local or synced folder. Kept so the app
/// still runs while the Entra registration is being set up, and for any site
/// that is allowed to hold the file locally.
/// </summary>
public class DiskRegistryFileSource : IRegistryFileSource
{
    private readonly AppParameters _parameters;

    public DiskRegistryFileSource(AppParameters parameters) => _parameters = parameters;

    private string Directory       => _parameters.Get("FamilyRegistryDir", "FamilyRegistry:Directory");
    private string FileNamePattern => _parameters.Get("FamilyRegistryFile", "FamilyRegistry:FileNamePattern");

    public string Describe(string clientNumber) =>
        LooksLikeUrl(FileNamePattern)
            ? FileNamePattern
            : Path.Combine(Directory, FileNamePattern.Replace("{client}", clientNumber));

    private static bool LooksLikeUrl(string value) =>
        value.Contains("://", StringComparison.Ordinal);

    public Task<Stream> OpenAsync(string clientNumber, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(Directory) || string.IsNullOrWhiteSpace(FileNamePattern))
            throw new InvalidOperationException(
                "לא הוגדרה תיקיית קובץ רישום אוכלוסין. יש להגדיר FamilyRegistryDir ו-FamilyRegistryFile בפרמטרים.");

        // A SharePoint/OneDrive address in the file-name parameter: Path.Combine
        // would glue it onto the folder and the error would name a path nobody
        // ever configured. Reading from the cloud is a different source, not a
        // different file name.
        if (LooksLikeUrl(Directory) || LooksLikeUrl(FileNamePattern))
            throw new InvalidOperationException(
                "כתובת אינטרנט הוגדרה כקובץ רישום אוכלוסין, אך קריאה מקומית אינה יכולה לקרוא כתובת. " +
                "לקריאה מ-SharePoint/OneDrive יש להגדיר RegistrySource = graph ואת פרמטרי הגישה " +
                "(RegistryGraphTenantId, RegistryGraphClientId, RegistryGraphSecret, RegistryGraphDriveId, RegistryGraphPath). " +
                "לקריאה מתיקייה מקומית יש להגדיר ב-FamilyRegistryFile שם קובץ בלבד.");

        string path = Describe(clientNumber);

        if (!File.Exists(path))
            throw new FileNotFoundException($"קובץ רישום אוכלוסין לא נמצא:\n{path}", path);

        // FileShare.ReadWrite so the file can stay open in Excel, or be touched
        // by OneDrive sync, while we read it.
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                                       FileShare.ReadWrite | FileShare.Delete);

        return Task.FromResult(stream);
    }
}

/// <summary>
/// Downloads the workbook from SharePoint / OneDrive through the Graph REST API
/// straight into memory. Nothing is written to disk at any point.
///
/// Talks to Graph over plain HTTP rather than pulling in the Microsoft.Graph SDK:
/// this needs one token and one GET, and the SDK is a large dependency to carry
/// for that.
///
/// Configuration (tbMainParameters, falling back to appsettings):
///   RegistryGraphTenantId  — the Entra tenant
///   RegistryGraphClientId  — the registered application
///   RegistryGraphSecret    — DPAPI-encrypted, like the SQL password
///   RegistryGraphDriveId   — the document library's drive id
///   RegistryGraphPath      — path within the drive, may contain {client}
///
/// The registration should hold Sites.Selected granted on that one library, not
/// Files.Read.All — the app has no business being able to read the tenant.
/// </summary>
public class GraphRegistryFileSource : IRegistryFileSource
{
    private readonly AppParameters _parameters;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<GraphRegistryFileSource> _log;

    // One token serves every request until it expires; asking per lookup would
    // add a round trip to Entra on each client search.
    private string? _token;
    private DateTimeOffset _tokenExpires = DateTimeOffset.MinValue;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    public GraphRegistryFileSource(AppParameters parameters, IHttpClientFactory http,
                                   ILogger<GraphRegistryFileSource> log)
    {
        _parameters = parameters;
        _http = http;
        _log = log;
    }

    private string TenantId => _parameters.Get("RegistryGraphTenantId", "Registry:Graph:TenantId");
    private string ClientId => _parameters.Get("RegistryGraphClientId", "Registry:Graph:ClientId");
    private string DriveId  => _parameters.Get("RegistryGraphDriveId",  "Registry:Graph:DriveId");
    private string PathInDrive => _parameters.Get("RegistryGraphPath",  "Registry:Graph:Path");

    /// <summary>Encrypted at rest the same way the database password is.</summary>
    private string ClientSecret
    {
        get
        {
            string encrypted = _parameters.Get("RegistryGraphSecret", "Registry:Graph:Secret");

            if (string.IsNullOrWhiteSpace(encrypted))
                throw new InvalidOperationException(
                    "לא הוגדרה סיסמת גישה לקובץ רישום אוכלוסין בענן (RegistryGraphSecret).");

            return Classes.SecretProtector.Decrypt(encrypted);
        }
    }

    public string Describe(string clientNumber) =>
        $"{DriveId}:/{PathInDrive.Replace("{client}", clientNumber)}";

    public async Task<Stream> OpenAsync(string clientNumber, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(TenantId) || string.IsNullOrWhiteSpace(ClientId)
            || string.IsNullOrWhiteSpace(DriveId) || string.IsNullOrWhiteSpace(PathInDrive))
        {
            throw new InvalidOperationException(
                "לא הוגדרה גישה לקובץ רישום אוכלוסין בענן. יש להגדיר " +
                "RegistryGraphTenantId, RegistryGraphClientId, RegistryGraphDriveId ו-RegistryGraphPath בפרמטרים.");
        }

        string token = await GetTokenAsync(ct);
        string itemPath = PathInDrive.Replace("{client}", clientNumber).TrimStart('/');

        var client = _http.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);   // the registry workbook is large

        string url = $"https://graph.microsoft.com/v1.0/drives/{DriveId}/root:/{Uri.EscapeDataString(itemPath).Replace("%2F", "/")}:/content";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new FileNotFoundException(
                $"קובץ רישום אוכלוסין לא נמצא בענן:\n{Describe(clientNumber)}");

        if (!response.IsSuccessStatusCode)
        {
            // The body can carry the citizen's file name; the status is enough.
            _log.LogError("Graph download failed with {Status} for drive {Drive}.",
                          response.StatusCode, DriveId);

            throw new InvalidOperationException(
                $"שגיאה בקריאת קובץ רישום אוכלוסין מהענן ({(int)response.StatusCode}).");
        }

        // ClosedXML seeks, so the whole workbook has to be in memory — which is
        // the point: it is read here and never written anywhere.
        var buffer = new MemoryStream();
        await response.Content.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        return buffer;
    }

    /// <summary>Client-credentials token, cached until shortly before it expires.</summary>
    private async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _tokenExpires)
            return _token;

        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_token is not null && DateTimeOffset.UtcNow < _tokenExpires)
                return _token;

            var client = _http.CreateClient();

            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"]     = ClientId,
                ["client_secret"] = ClientSecret,
                ["scope"]         = "https://graph.microsoft.com/.default",
                ["grant_type"]    = "client_credentials",
            });

            using var response = await client.PostAsync(
                $"https://login.microsoftonline.com/{TenantId}/oauth2/v2.0/token", form, ct);

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    $"שגיאה באימות מול הענן ({(int)response.StatusCode}). " +
                    "יש לבדוק את הרשמת היישום ואת הסיסמה.");

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;

            _token = root.GetProperty("access_token").GetString()
                     ?? throw new InvalidOperationException("לא התקבל אסימון גישה מהענן.");

            // Renew a minute early so a token cannot expire mid-request.
            int seconds = root.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 3600;
            _tokenExpires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, seconds - 60));

            return _token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }
}
