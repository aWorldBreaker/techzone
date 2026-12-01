using System.ClientModel;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using TechZone.Data;
using TechZone.Models;
using TechZone.Services;

var builder = WebApplication.CreateBuilder(args);

// MVC + Razor Views
builder.Services.AddControllersWithViews();

// Session (gio hang khach vang lai) - het phien thi mat, khong luu DB
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromHours(2);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    if (builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("PcBuilder:DemoCatalog"))
        options.Cookie.Name = ".TechZone.PcDemo.Session";
});

// EF Core + SQLite (demo). Doi sang SQL Server: doi chuoi ket noi + goi
// UseSqlServer thay cho UseSqlite trong dong duoi.
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// Identity: tai khoan Khach / Admin
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredLength = 6;
        options.User.RequireUniqueEmail = true;
        // SEC-03: khoa tai khoan 5 phut sau 5 lan dang nhap sai lien tiep.
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/Login";
});

builder.Services.AddHttpContextAccessor();
builder.Services.Configure<TechZone.Services.VatOptions>(builder.Configuration.GetSection("Vat"));
builder.Services.Configure<TechZone.Services.LoyaltyOptions>(builder.Configuration.GetSection("Loyalty"));
builder.Services.AddScoped<TechZone.Services.VatService>();
builder.Services.AddScoped<TechZone.Services.CartService>();
builder.Services.AddScoped<TechZone.Services.PriceCalculationService>();
builder.Services.AddScoped<TechZone.Services.LoyaltyService>();
builder.Services.AddScoped<TechZone.Services.VoucherService>();
builder.Services.AddScoped<TechZone.Services.NotificationService>();
builder.Services.AddScoped<TechZone.Services.CheckoutService>();
builder.Services.AddScoped<TechZone.Services.OrderService>();
builder.Services.AddScoped<TechZone.Services.RefundService>();
builder.Services.AddScoped<TechZone.Services.ReturnService>();
builder.Services.AddSingleton<ProductAdvisor>();
builder.Services.AddSingleton<PcBuilderCatalog>();
builder.Services.AddScoped<PcBuilder>();

var aiModel = builder.Configuration["Ai:Model"]?.Trim();
var aiKey = builder.Configuration["Ai:ApiKey"]?.Trim();
var aiEndpoint = builder.Configuration["Ai:Endpoint"]?.Trim();
if (!string.IsNullOrEmpty(aiModel))
{
    var endpoint = new Uri(string.IsNullOrEmpty(aiEndpoint) ? "https://api.openai.com/v1" : aiEndpoint, UriKind.Absolute);
    if (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.IsLoopback && endpoint.Scheme == Uri.UriSchemeHttp))
        throw new InvalidOperationException("Ai:Endpoint phải dùng HTTPS hoặc HTTP trên máy cục bộ.");

    if (endpoint.IsLoopback || !string.IsNullOrEmpty(aiKey))
    {
        builder.Services.AddSingleton<IChatClient>(_ => new ChatClient(aiModel,
            new ApiKeyCredential(string.IsNullOrEmpty(aiKey) ? "local" : aiKey),
            new OpenAIClientOptions { Endpoint = endpoint }).AsIChatClient());
    }
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(ProductAdvisor.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 8,
            Window = TimeSpan.FromMinutes(1),
        }));
    options.OnRejected = (context, token) =>
    {
        context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        return new ValueTask(context.HttpContext.Response.WriteAsync("Bạn đã gửi nhiều yêu cầu tư vấn. Hãy thử lại sau một phút.", token));
    };
});

var app = builder.Build();

// Seed du lieu that (danh muc, san pham, voucher, flash sale, don mau, tai khoan demo)
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    await SeedData.InitializeAsync(services);
    await services.GetRequiredService<PcBuilderCatalog>().PrepareAsync(services.GetRequiredService<AppDbContext>());
}

// SEC-01: canh bao neu tai khoan demo dang bat — mac dinh TAT (xem
// SeedData: DemoAccounts:Enabled mac dinh false o moi moi truong, mat khau
// chi cap qua bien moi truong). Bat chu dong moi seed demo.
if (builder.Configuration.GetValue<bool>("DemoAccounts:Enabled", false))
    app.Logger.LogWarning("DemoAccounts đang BẬT: tài khoản demo được seed từ cấu hình — TẮT trước khi public/production (DemoAccounts__Enabled=false) và xóa/vô hiệu tài khoản demo cũ trong DB.");

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// M6-2: trang 404 than thien — NotFound() hoac khong co route khop thi
// chay lai /Home/Error404 (giu nguyen status 404, khong redirect).
app.UseStatusCodePagesWithReExecute("/Home/Error404");

app.UseHttpsRedirection();
// Phuc vu file .glb/.gltf cho viewer 3D: StaticFiles mac dinh khong biet
// dinh dang nay nen tra 404. Them mapping MIME chuan.
var contentTypeProvider = new FileExtensionContentTypeProvider();
contentTypeProvider.Mappings[".glb"] = "model/gltf-binary";
contentTypeProvider.Mappings[".gltf"] = "model/gltf+json";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypeProvider });
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
if (app.Services.GetRequiredService<PcBuilderCatalog>().Enabled)
{
    var sessionCookie = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SessionOptions>>().Value.Cookie.Name!;
    // Session commits the whole document. Cover its commit as well as reads and writes from other request paths.
    var sessionLocks = Enumerable.Range(0, 256).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    app.Use(async (context, next) =>
    {
        var cookie = context.Request.Cookies[sessionCookie];
        if (string.IsNullOrEmpty(cookie))
        {
            await next(context);
            return;
        }
        var gate = sessionLocks[(uint)StringComparer.Ordinal.GetHashCode(cookie) % (uint)sessionLocks.Length];
        await gate.WaitAsync(context.RequestAborted);
        try { await next(context); }
        finally { gate.Release(); }
    });
}
app.UseSession();

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
