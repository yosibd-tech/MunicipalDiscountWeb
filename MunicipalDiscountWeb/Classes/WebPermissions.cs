using System.Security.Claims;

namespace MunicipalDiscountWeb.Classes;

/// <summary>
/// The site's pages and the permission each one needs. The keys are rows in
/// tbUserPermissions, granted in MonicipalYBD's permissions screen (the one
/// permissions screen of the system): DiscountEligibility is listed there under
/// "ניהול הנחות", PhoneCalls under "פעולות גביה". An administrator (tbUsers.IsAdmin,
/// role "Admin" at login) sees every page.
///
/// "/" sends a user to the first page they may open (Program.cs), so a worker
/// with one page never sees a menu.
/// </summary>
public static class WebPermissions
{
    public const string DiscountEligibility = "DiscountEligibility";
    public const string PhoneCalls = "PhoneCalls";

    public sealed record WebPage(string Key, string Url, string Title);

    /// <summary>In menu order; the first one a user may open is their start page.</summary>
    public static readonly IReadOnlyList<WebPage> Pages = new[]
    {
        new WebPage(DiscountEligibility, "eligibility", "בדיקת זכאות להנחה"),
        new WebPage(PhoneCalls, "calls", "שיחות גבייה"),
    };

    public static bool Has(ClaimsPrincipal user, string key) =>
        user.IsInRole("Admin") || user.HasClaim("permission", key);

    public static IEnumerable<WebPage> PagesFor(ClaimsPrincipal user) =>
        Pages.Where(p => Has(user, p.Key));
}
