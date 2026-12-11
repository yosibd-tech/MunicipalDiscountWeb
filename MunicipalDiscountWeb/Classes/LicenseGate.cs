using GoSupport.Licensing;

namespace MunicipalDiscountWeb.Classes;

// The GoSupport license check for the site (GoSupportLicensing\LicenseCore).
// Active only in package builds: build_install_package.ps1 passes
// -p:EnforceLicense=true, which defines ENFORCE_LICENSE. A plain build (the
// developer's machine) never checks, and nothing on the server can turn the
// check off. The result is cached for 5 minutes, so a license installed with
// GoSupportLicense.exe (double-click on the .golic file) is picked up without
// restarting the service.
public static class LicenseGate
{
#if ENFORCE_LICENSE
    public const bool Enforced = true;
#else
    public const bool Enforced = false;
#endif

    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);
    private static readonly object Sync = new();
    private static LicenseStatus? _status;
    private static DateTime _checkedUtc;

    // null when the check is not enforced (development build).
    public static LicenseStatus? Current
    {
        get
        {
            if (!Enforced) return null;
            lock (Sync)
            {
                if (_status == null || DateTime.UtcNow - _checkedUtc > CacheFor)
                {
                    string? conn = null;
                    try { conn = DatabaseConfig.ConnectionString; } catch { }
                    try { _status = LicenseService.Check(LicensedApp.MunicipalDiscountWeb, conn); }
                    catch (Exception ex)
                    {
                        // A crash inside the check must not open the site.
                        _status = new LicenseStatus
                        {
                            App = LicensedApp.MunicipalDiscountWeb,
                            Result = LicenseResult.Invalid,
                            Detail = ex.Message,
                        };
                    }
                    _checkedUtc = DateTime.UtcNow;
                }
                return _status;
            }
        }
    }

    // The warning line for the staff layout, or null.
    public static string? WarningText
    {
        get
        {
            var s = Current;
            return s != null && s.ShouldWarn ? $"{s.Message} {s.ContactLine}" : null;
        }
    }

    // Every request except static files: when the license does not allow the
    // site to run, a plain Hebrew page with the reason and the fingerprint (503).
    public static void UseLicenseGate(this WebApplication app)
    {
        if (!Enforced) return;
        app.Use(async (ctx, next) =>
        {
            var s = Current;
            if (s == null || s.CanRun)
            {
                await next();
                return;
            }
            app.Logger.LogError("License check failed: {Status}", s.ToString());
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            string E(string v) => System.Net.WebUtility.HtmlEncode(v);
            await ctx.Response.WriteAsync(
                "<!DOCTYPE html><html dir='rtl' lang='he'><head><meta charset='utf-8'><title>האתר נעול</title></head>" +
                "<body style='font-family:Arial,sans-serif;margin:40px'><h2>האתר אינו זמין — רישיון</h2>" +
                $"<p>{E(s.Message)}</p>" +
                $"<p>טביעת האצבע של השרת: <b dir='ltr' style='font-family:Consolas,monospace'>{E(s.Fingerprint)}</b></p>" +
                $"<p>{E(s.ContactLine)}</p></body></html>");
        });
    }
}
