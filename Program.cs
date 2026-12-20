using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.IO;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Boma;
using Trustline.Boma.Data;
using Trustline.Boma.Services;
using Trustline.Audit;
using BomaFiti.Services.WhatsApp;

var builder = WebApplication.CreateBuilder(args);

// ============================================================
//  SERVICES
// ============================================================

builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditIdentityProvider, HttpAuditIdentityProvider>();

// Session - backs the SuperAdmin "Acting As" support-access mode
// (CurrentCompanyContext reads/writes ActingAsCompanyId here), and holds the
// parsed spreadsheet between the upload and compose steps of Custom SMS.
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromHours(4);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SecurePolicy = Microsoft.AspNetCore.Http.CookieSecurePolicy.Always;
    options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax;
});

// Persist Data Protection keys to disk so auth cookies, antiforgery tokens
// and TempData survive an app restart - without this, every restart silently
// invalidates every signed-in session and produces stale-cookie 400s.
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(
        Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys")))
    .SetApplicationName("BomaFiti");

// Kestrel caps request bodies at 30 MB by default, and enforces it BEFORE MVC
// sees the request - so a [RequestSizeLimit] attribute on an action never gets
// the chance to apply. Raising it here to a little over the 5 MB the image
// service accepts means an oversized upload is rejected by our own validation
// with a readable message, rather than by the server dropping the connection
// and leaving the browser to report ERR_CONNECTION_RESET.
builder.Services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(options =>
{
    options.Limits.MaxRequestBodySize = 10 * 1024 * 1024; // 10 MB
});

// The form-parsing limit is separate from Kestrel's and must be raised too -
// multipart uploads hit this one on their way through model binding.
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 10 * 1024 * 1024;
});

// QuestPDF's licence mode must be declared before any document is generated.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

// ---------- Databases ----------

// The platform's own schema: Identity, companies, modules, SMS, airtime.
builder.Services.AddDbContext<BomaPlatformDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddDbContext<BomaDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        b => b.MigrationsAssembly("BomaFiti")));
builder.Services.AddScoped<ICurrentPropertyScope, CurrentPropertyScope>();

builder.Services.AddScoped<IInvoiceGenerator, InvoiceGenerator>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<IInvoiceVoidService, InvoiceVoidService>();
builder.Services.AddScoped<IBomaReportService, BomaReportService>();
builder.Services.AddScoped<IBomaInvoiceNotifier, BomaInvoiceNotifier>();
builder.Services.AddScoped<IBomaPaymentReceiptNotifier, BomaPaymentReceiptNotifier>();
builder.Services.AddScoped<IBomaWaterBillNotifier, BomaWaterBillNotifier>();
builder.Services.Configure<WhatsAppCloudApiOptions>(builder.Configuration.GetSection("WhatsApp"));
builder.Services.AddSingleton<WhatsAppCompanyOptionsProvider>();
builder.Services.AddHttpClient<IWhatsAppCloudApiClient, WhatsAppCloudApiClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddScoped<IBomaBillingRunService, BomaBillingRunService>();
builder.Services.AddScoped<Trustline.Boma.Services.TenantDataRetentionService>();

// ---------- Identity ----------

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequiredLength = 12;
    options.Password.RequireDigit = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireNonAlphanumeric = false;
})
    .AddEntityFrameworkStores<BomaPlatformDbContext>()
    .AddDefaultTokenProviders();
builder.Services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, ApplicationUserClaimsPrincipalFactory>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "BomaFiti.Identity";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = Microsoft.AspNetCore.Http.CookieSecurePolicy.Always;
    options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax;
});

// ---------- Authorization ----------

// Turns [Authorize(Policy = "ModuleAccess:communications")] into a real check
// at runtime: the company must have the module ticked AND the specific user
// must have been granted it, unless they are an Owner.
builder.Services.AddSingleton<IAuthorizationPolicyProvider, BomaFiti.Authorization.ModuleAccessPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, BomaFiti.Authorization.ModuleAccessHandler>();

builder.Services.AddScoped<BomaFiti.Authorization.IPermissionService,
    BomaFiti.Authorization.PermissionService>();

builder.Services.AddScoped<BomaFiti.Authorization.IPermissionMatrixService,
    BomaFiti.Authorization.PermissionMatrixService>();

builder.Services.AddScoped<IAuthorizationHandler, BomaFiti.Authorization.AreaAccessHandler>();

// Resolves the effective CompanyId per request - a company user's own
// company, or (for a SuperAdmin in "Acting As" mode) the tenant they are
// currently supporting.
builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>();

// ---------- Email ----------

builder.Services.Configure<BomaFiti.Services.EmailSettings>(
    builder.Configuration.GetSection("Email"));
builder.Services.AddScoped<BomaFiti.Services.IEmailSender,
    BomaFiti.Services.ZohoSmtpEmailSender>();

// ---------- Advanta: SMS ----------

// Registered via AddHttpClient so the HttpClient is pooled and its lifetime
// managed correctly - constructing one per request causes socket exhaustion
// under load.
builder.Services.AddSingleton<BomaFiti.Services.Sms.CustomSmsGatewaySettingsProtector>();
builder.Services.Configure<BomaFiti.Services.Sms.AdvantaSettings>(
    builder.Configuration.GetSection("Advanta"));

builder.Services.AddHttpClient<BomaFiti.Services.Sms.IAdvantaSmsClient,
    BomaFiti.Services.Sms.AdvantaSmsClient>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(30);
    });

// ---------- Advanta: Airtime ----------

// A separate client because airtime authenticates completely differently -
// App-Key and App-Token as HTTP headers, rather than apikey and partnerID in
// the request body.
//
// The 60-second timeout is deliberately longer than the SMS client's: a
// 1,000-recipient disbursement is more work, and a timeout here is genuinely
// dangerous because the money may already have moved.
builder.Services.AddHttpClient<BomaFiti.Services.Sms.IAirtimeClient,
    BomaFiti.Services.Sms.AirtimeClient>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(60);
    });

// ---------- Communications services ----------

builder.Services.AddScoped<BomaFiti.Services.Sms.ISmsSendService,
    BomaFiti.Services.Sms.SmsSendService>();

// Boma Fiti's own reseller settings are held in its database rather than
// config, so they can be rotated from the platform administration UI.
builder.Services.AddScoped<BomaFiti.Services.Sms.IPlatformSettingsService,
    BomaFiti.Services.Sms.PlatformSettingsService>();

// Reads real balances from Advanta for both the parent account and each
// tenant, storing the last-known figure with its timestamp.
builder.Services.AddScoped<BomaFiti.Services.Sms.ISmsBalanceService,
    BomaFiti.Services.Sms.SmsBalanceService>();

// Expands recipient group selections into concrete phone numbers - both
// dynamic groups resolved by query at send time, and static address-book
// groups.
builder.Services.AddScoped<BomaFiti.Services.Sms.IRecipientResolver,
    BomaFiti.Services.Sms.RecipientResolver>();

builder.Services.AddScoped<BomaFiti.Services.Sms.IAirtimeService,
    BomaFiti.Services.Sms.AirtimeService>();

// ---------- M-Pesa ----------

builder.Services.Configure<BomaFiti.Services.Payments.MpesaSettings>(
    builder.Configuration.GetSection("Mpesa"));
builder.Services.AddHttpClient<BomaFiti.Services.Payments.IMpesaService,
    BomaFiti.Services.Payments.MpesaService>();
builder.Services.AddHttpClient<BomaFiti.Services.Payments.IResellerCreditService,
    BomaFiti.Services.Payments.ResellerCreditService>();

builder.Services.AddScoped<BomaFiti.Services.ICompanyBillingCycleProcessor,
    BomaFiti.Services.CompanyBillingCycleProcessor>();
builder.Services.AddHostedService<BomaFiti.Services.CompanyBillingCycleWorker>();

var app = builder.Build();



// ============================================================
//  PIPELINE
// ============================================================

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    var requestPath = context.Request.Path;
    if (requestPath.StartsWithSegments("/account") || requestPath.StartsWithSegments("/Dashboard") || requestPath.StartsWithSegments("/Boma") || requestPath.StartsWithSegments("/Communications") || requestPath.StartsWithSegments("/SuperAdmin") || requestPath.StartsWithSegments("/Tenant"))
        context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    await next();
});
app.UseStaticFiles();

app.UseRouting();

// Session must sit between routing and authentication - the "Acting As"
// company id is read during authorization, so it has to be available by then.
app.UseSession();

app.UseAuthentication();
app.UseMiddleware<PropertyScopeMiddleware>();
app.UseAuthorization();

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

// Seed Boma roles, the internal platform company, and its first SuperAdmin.
// Idempotent - safe to run on every start.
using (var scope = app.Services.CreateScope())
{
    await BomaFiti.Data.Seed.DbSeeder.SeedAsync(scope.ServiceProvider);
    await BomaFiti.Authorization.PermissionBackfill.RunAsync(scope.ServiceProvider);
}

app.Run();
