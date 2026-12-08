// ============================================================
// Người thực hiện: Đinh Anh Tuấn – MSSV 2410900083
// Công việc: W7-04 – đăng ký DI, middleware, tích hợp các phân hệ (tuần 7, nhánh feature/tuan-tich-hop)
// Đề tài DT10 LibManager – Nhóm 07 – K24CNT1
// ============================================================

using System.Globalization;
using LibManager.Web.Data;
using LibManager.Web.Models.Entities;
using LibManager.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ---------- Dữ liệu & Identity
builder.Services.AddDbContext<LibraryDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddIdentity<AppUser, IdentityRole>(o =>
    {
        o.Password.RequiredLength = 6;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequireUppercase = true;
        o.User.RequireUniqueEmail = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        o.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<LibraryDbContext>()
    .AddDefaultTokenProviders()
    .AddErrorDescriber<VietnameseIdentityErrorDescriber>();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.SlidingExpiration = true;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    // API trả 401/403 thay vì chuyển hướng tới trang đăng nhập.
    o.Events.OnRedirectToLogin = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api")) { ctx.Response.StatusCode = 401; return Task.CompletedTask; }
        ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask;
    };
    o.Events.OnRedirectToAccessDenied = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api")) { ctx.Response.StatusCode = 403; return Task.CompletedTask; }
        ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask;
    };
});

// ---------- Nghiệp vụ
builder.Services.Configure<LibraryOptions>(builder.Configuration.GetSection(LibraryOptions.Section));
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection(SmtpOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IAppEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<IReservationService, ReservationService>();
builder.Services.AddScoped<ICirculationService, CirculationService>();
builder.Services.AddScoped<ICopyLookupService, CopyLookupService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IScanLogService, ScanLogService>();
builder.Services.AddHostedService<ReminderBackgroundService>();
builder.Services.AddHttpClient<IIsbnInfoService, OpenLibraryIsbnService>(c =>
{
    c.BaseAddress = new Uri("https://openlibrary.org/");
    c.Timeout = TimeSpan.FromSeconds(6);
});

// ---------- MVC + API
builder.Services.AddControllersWithViews(o =>
{
    // Chống CSRF cho mọi request ghi (POST/PUT/DELETE), kể cả API gọi từ jQuery/React (header RequestVerificationToken).
    o.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute());
});
builder.Services.AddAntiforgery(o => o.HeaderName = "RequestVerificationToken");
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "LibManager API", Version = "v1", Description = "Web API của hệ thống quản lý thư viện LibManager (DT10 – Nhóm 07)" });
    c.DocInclusionPredicate((_, api) => api.RelativePath?.StartsWith("api/") == true);
    var xml = Path.Combine(AppContext.BaseDirectory, "LibManager.Web.xml");
    if (File.Exists(xml)) c.IncludeXmlComments(xml);
});

var app = builder.Build();

// ---------- Văn hóa vi-VN (định dạng ngày, số)
var vi = new CultureInfo("vi-VN");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(vi),
    SupportedCultures = new[] { vi },
    SupportedUICultures = new[] { vi },
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.DocumentTitle = "LibManager API");
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}
// Trang lỗi thân thiện cho giao diện web (API giữ nguyên mã trạng thái/ProblemDetails).
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api"),
    b => b.UseStatusCodePagesWithReExecute("/Home/StatusCode/{0}"));

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// Cấp cookie XSRF-TOKEN để JavaScript (jQuery/React) đọc và gửi lại trong header.
app.Use(async (ctx, next) =>
{
    if (HttpMethods.IsGet(ctx.Request.Method) && !ctx.Request.Path.StartsWithSegments("/api"))
    {
        var af = ctx.RequestServices.GetRequiredService<IAntiforgery>();
        var tokens = af.GetAndStoreTokens(ctx);
        ctx.Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions { HttpOnly = false, SameSite = SameSiteMode.Strict, Secure = ctx.Request.IsHttps });
    }
    await next();
});

app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");

// ---------- Tạo CSDL + dữ liệu mẫu
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var db = scope.ServiceProvider.GetRequiredService<LibraryDbContext>();
    if (db.Database.GetMigrations().Any())
        await db.Database.MigrateAsync();          // khuyến nghị: dotnet ef migrations add InitialCreate
    else
        await db.Database.EnsureCreatedAsync();    // dự phòng khi chưa tạo migration
    await DbSeeder.SeedAsync(scope.ServiceProvider, logger);
}

app.Run();

public partial class Program { }
