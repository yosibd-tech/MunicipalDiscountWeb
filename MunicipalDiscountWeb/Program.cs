using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using MunicipalDiscountWeb.Classes;
using MunicipalDiscountWeb.Components;
using MunicipalDiscountWeb.Services;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // A Windows Service starts with a system32 working directory, so anchor the
    // content root to the exe folder or appsettings.json / wwwroot go missing.
    ContentRootPath = AppContext.BaseDirectory,
});

// No-op when launched from a console or Visual Studio; takes effect under sc.exe.
builder.Host.UseWindowsService();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "MunicipalDiscount.Auth";
        options.LoginPath = "/login";
        // Signed in but without this page's permission: a page that says so and
        // links to the pages they do have (sending them to /login looked like
        // the sign-in had failed).
        options.AccessDeniedPath = "/no-access";
        // 30 minutes without a request signs the user out (user, 2026-11-27).
        // The sign-in cookie is a session cookie, but Edge/Chrome often keep
        // running after the window closes (startup boost, restore session), so
        // only this timeout reliably brings a shared computer back to the login
        // page. Sliding: each request renews it. The login page remembers the
        // user name (Login.razor), so signing in again is just the password.
        options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
        options.SlidingExpiration = true;
    });

// One policy per page, named after its permission key (WebPermissions).
builder.Services.AddAuthorization(options =>
{
    foreach (var page in WebPermissions.Pages)
        options.AddPolicy(page.Key, p => p.RequireAssertion(ctx => WebPermissions.Has(ctx.User, page.Key)));
});
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();

builder.Services.AddSingleton<AppParameters>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<EligibilityService>();
builder.Services.AddScoped<FamilyRegistryService>();
builder.Services.AddScoped<CallQueueService>();

// Where the population-registry workbook is read from. "graph" downloads it from
// SharePoint/OneDrive into memory and never writes it to disk, which is what
// מרשם אוכלוסין data requires; "disk" is the original local-folder read, kept for
// sites allowed to hold the file and for running before the Entra registration
// exists. Set RegistrySource in tbMainParameters.
builder.Services.AddHttpClient();
builder.Services.AddScoped<IRegistryFileSource>(sp =>
{
    var parameters = sp.GetRequiredService<AppParameters>();
    string source = parameters.Get("RegistrySource", "Registry:Source", "disk");

    return source.Equals("graph", StringComparison.OrdinalIgnoreCase)
        ? new GraphRegistryFileSource(parameters,
                                      sp.GetRequiredService<IHttpClientFactory>(),
                                      sp.GetRequiredService<ILogger<GraphRegistryFileSource>>())
        : new DiskRegistryFileSource(parameters);
});

var app = builder.Build();

// The database must be the version this build needs; the site never changes
// it (the installer does). On a mismatch every request gets the reason instead
// of a page that would fail half-way.
DbVersionCheck.Run();
if (DbVersionCheck.Warning != null)
    app.Logger.LogWarning("{Warning}", DbVersionCheck.Warning);
if (DbVersionCheck.BlockingProblem != null)
{
    app.Logger.LogError("Database check failed: {Problem}", DbVersionCheck.BlockingProblem);
    app.Run(async ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync(
            "<!DOCTYPE html><html dir='rtl' lang='he'><head><meta charset='utf-8'><title>האתר אינו זמין</title></head>" +
            "<body style='font-family:Arial,sans-serif;margin:40px'><h2>האתר אינו זמין כרגע</h2><p>" +
            System.Net.WebUtility.HtmlEncode(DbVersionCheck.BlockingProblem) +
            "</p><p>לפנות למנהל המערכת.</p></body></html>");
    });
    app.Run();
    return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

// No HTTPS redirect: this runs plain HTTP on the municipal LAN (see SETUP.md).
app.UseStaticFiles();

// The GoSupport license (package builds only): locked → a page with the reason.
app.UseLicenseGate();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Logout is a plain POST rather than a Blazor form so it works from the layout
// on both static and interactive pages.
app.MapPost("/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).DisableAntiforgery();

// The start page: the first page this user may open (eligibility for the
// clerks, the call list for the phone-call workers), or the no-access page.
app.MapGet("/", (HttpContext http) =>
{
    var first = WebPermissions.PagesFor(http.User).FirstOrDefault();
    return Results.Redirect(first is null ? "/no-access" : "/" + first.Url);
}).RequireAuthorization();

app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

app.Run();
