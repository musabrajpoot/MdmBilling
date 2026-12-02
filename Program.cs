using MdmBilling.Data;
using MdmBilling.Models;
using MdmBilling.Services;
using MdmBilling.Services.Reports;
using MdmBilling.Services.Udil;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

var pathBase = builder.Environment.IsDevelopment() ? "" : "/mdmbilling";
var cookiePath = string.IsNullOrEmpty(pathBase) ? "/" : pathBase;

// Serilog configuration
builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .WriteTo.Console()
    .WriteTo.File(
        Path.Combine(ctx.HostingEnvironment.ContentRootPath, "logs", "mdm-.log"),
        rollingInterval: RollingInterval.Day));

// Database configuration
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("AppDb")));

// Identity configuration
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequiredLength = 10;
    options.Password.RequireNonAlphanumeric = true;

    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(2);

    options.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// Authentication cookie configuration
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";

    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.SlidingExpiration = true;

    options.Cookie.Path = cookiePath;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// Antiforgery cookie configuration aligned with pathBase
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Path = cookiePath;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// Data Protection configuration (persisted inside ContentRootPath\keys)
var configuredKeysPath = builder.Configuration["DataProtection:KeysPath"];
var keysDir = new DirectoryInfo(
    string.IsNullOrWhiteSpace(configuredKeysPath)
        ? Path.Combine(builder.Environment.ContentRootPath, "keys")
        : configuredKeysPath);

builder.Services.AddDataProtection()
    .SetApplicationName("MdmBilling")
    .PersistKeysToFileSystem(keysDir);

// Dependency injection
builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<UserStatusFilter>();
builder.Services.AddScoped<UserService>();

// Server management
builder.Services.AddSingleton<CredentialProtector>();
builder.Services.AddScoped<ServerService>();

// Batch management
builder.Services.AddSingleton<FileStorage>();
builder.Services.AddSingleton<ExcelBatchReader>();
builder.Services.AddScoped<BatchService>();

// Processing
builder.Services.Configure<ProcessingOptions>(
    builder.Configuration.GetSection("Processing"));

builder.Services.AddSingleton<ProcessingQueue>();
builder.Services.AddHostedService<ProcessingWorker>();
builder.Services.AddScoped<ProcessingService>();

// UDIL access: fake data or the real MySQL reader
builder.Services.Configure<UdilOptions>(
    builder.Configuration.GetSection("Udil"));

builder.Services.AddSingleton<UdilConnectionFactory>();

if (builder.Configuration.GetValue<bool>("Udil:UseFake"))
{
    builder.Services.AddScoped<IUdilReader, FakeUdilReader>();
}
else
{
    builder.Services.AddScoped<IUdilReader, UdilReader>();
}

// Reports
builder.Services.AddSingleton<ExcelReportWriter>();
builder.Services.AddSingleton<PdfReportWriter>();
builder.Services.AddSingleton<GroupExcelWriter>();
builder.Services.AddSingleton<AbstractExcelWriter>();
builder.Services.AddSingleton<ConsolidatedRunExcelWriter>();
builder.Services.AddScoped<ReportService>();

// Email
builder.Services.Configure<EmailOptions>(
    builder.Configuration.GetSection("Email"));
builder.Services.AddScoped<EmailService>();

// Dashboard
builder.Services.AddSingleton<ServerHealthCache>();
builder.Services.AddScoped<DashboardService>();

// MVC configuration
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(
        new AuthorizeFilter(
            new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build()));

    options.Filters.AddService<UserStatusFilter>();
});

var app = builder.Build();

if (!string.IsNullOrEmpty(pathBase))
{
    app.UsePathBase(pathBase);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseStatusCodePages();

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseSerilogRequestLogging();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

await DbSeeder.SeedAsync(
    app.Services,
    app.Configuration);

app.Run();