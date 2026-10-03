using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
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
        options.AccessDeniedPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;
    });

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();

builder.Services.AddSingleton<AppParameters>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<EligibilityService>();
builder.Services.AddScoped<FamilyRegistryService>();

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

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

// No HTTPS redirect: this runs plain HTTP on the municipal LAN (see SETUP.md).
app.UseStaticFiles();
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

app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

app.Run();
