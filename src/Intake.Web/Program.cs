using System.Diagnostics;
using Intake.Application.Brand;
using Intake.Application.Products;
using Intake.Application.Tenancy;
using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Regional")
    ?? throw new InvalidOperationException("Set ConnectionStrings:Regional. The local value lives in appsettings.Development.json.");

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddIdentity<AppUser, IdentityRole<Guid>>(options =>
{
    options.Password.RequiredLength = 10;
    options.Password.RequireDigit = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireNonAlphanumeric = false;
    options.User.RequireUniqueEmail = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "wicket";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.LoginPath = "/";
    options.AccessDeniedPath = "/";
});

builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped<FirmDirectory>();
builder.Services.AddScoped<EntitlementService>();
builder.Services.AddScoped<IEntitlementGate>(services => services.GetRequiredService<EntitlementService>());
builder.Services.AddScoped<FirmProvisioningService>();
builder.Services.AddScoped<IFirmProvisioning>(services => services.GetRequiredService<FirmProvisioningService>());
builder.Services.AddScoped<BrandEditor>();
builder.Services.AddScoped<IBrandEditor>(services => services.GetRequiredService<BrandEditor>());
builder.Services.AddScoped<ClientBook>();
builder.Services.AddScoped<IClientBook>(services => services.GetRequiredService<ClientBook>());
builder.Services.AddScoped<SiteChrome>();
builder.Services.AddScoped<CaseDesk>();
builder.Services.AddSingleton<SmtpMail>();
builder.Services.AddSingleton<FirmMail>();
builder.Services.AddScoped<SourceMonitor>();
builder.Services.AddHttpClient("sources", client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddHostedService<WatchHostedService>();
builder.Services.AddRazorPages();

builder.Services.AddSingleton(BlobStores.Create(
    builder.Configuration["Blob:ConnectionString"],
    builder.Configuration["Blob:AccountUrl"],
    builder.Configuration["Blob:Container"]));

builder.Services.AddSingleton<ICaseReviewer>(_ =>
{
    if (string.Equals(builder.Configuration["Ai:Provider"], "azure", StringComparison.OrdinalIgnoreCase))
        return new AzureOpenAiReviewer(builder.Configuration["Ai:Deployment"]);
    return new FakeCaseReviewer();
});

if (string.Equals(builder.Configuration["Vision:Provider"], "xai", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddHttpClient<IDocumentVision, XaiDocumentVision>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(120);
    });
}
else
{
    builder.Services.AddSingleton<IDocumentVision, NoDocumentVision>();
}

var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    await next();
});
if (!app.Environment.IsDevelopment())
    app.UseHsts();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<TenantMiddleware>();
app.UseAuthorization();
app.MapRazorPages();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    await IntakeSeeder.PatchPlatformAsync(db);
    var catalogue = FindCatalogue(app);
    await IntakeSeeder.PatchFamilyFormAsync(db);
    await IntakeSeeder.PatchDocumentsAsync(db);
    await IntakeSeeder.PatchApplicationsAsync(db);
    await IntakeSeeder.PatchDraftsAsync(db);
    await IntakeSeeder.SeedAsync(scope.ServiceProvider, catalogue);
    await IntakeSeeder.EnsureMultiDemoAsync(scope.ServiceProvider);
    await IntakeSeeder.EnsurePlatformAsync(scope.ServiceProvider);
    await IntakeSeeder.PublishCurrentAsync(db, catalogue, repinOpenCases: app.Environment.IsDevelopment());
    await scope.ServiceProvider.GetRequiredService<IBlobStore>().EnsureAsync(CancellationToken.None);
}

app.Lifetime.ApplicationStarted.Register(() => OpenSite(app));
app.Run();

static void OpenSite(WebApplication app)
{
    if (!app.Environment.IsDevelopment())
        return;
    var url = app.Urls.FirstOrDefault(item => item.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        ?? app.Urls.FirstOrDefault(item => item.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        ?? "http://localhost:47231";
    Console.WriteLine("Opening " + url);
    try
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
    catch (System.ComponentModel.Win32Exception)
    {
        Console.WriteLine("The site is running at " + url + ".");
    }
}

static string FindCatalogue(WebApplication app)
{
    var configured = app.Configuration["Catalogue:Path"];
    if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        return configured;
    var besideApp = Path.Combine(AppContext.BaseDirectory, "catalogue", "ca-mvp.release.json");
    if (File.Exists(besideApp))
        return besideApp;
    return Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "catalogue", "ca-mvp.release.json"));
}

public sealed class AzureOpenAiReviewer : ICaseReviewer
{
    private readonly string? _deployment;

    public AzureOpenAiReviewer(string? deployment)
    {
        _deployment = deployment;
    }

    public string ModelName => string.IsNullOrWhiteSpace(_deployment) ? "azure-openai" : _deployment;
    public string PromptVersion => ReviewRules.PromptVersion;

    public ReviewResult Review(ReviewPacket packet)
    {
        throw new InvalidOperationException("Set Ai:Endpoint and a Key Vault secret before Azure OpenAI can review a file.");
    }
}

public sealed class TenantMiddleware
{
    private readonly RequestDelegate _next;

    public TenantMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, FirmDirectory directory)
    {
        var path = context.Request.Path.Value ?? "";
        if (path.StartsWith("/t/", StringComparison.OrdinalIgnoreCase))
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                Guid? userId = null;
                var raw = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                if (Guid.TryParse(raw, out var parsed))
                    userId = parsed;
                var opened = await directory.OpenAsync(parts[1], userId, context.RequestAborted);
                if (!opened)
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    await context.Response.WriteAsync("That firm was not found.");
                    return;
                }
            }
        }

        await _next(context);
    }
}
