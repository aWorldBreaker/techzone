using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TechZone.Data;
using TechZone.Models;
using TechZone.Services;

internal static class ThesisDemo
{
    public static async Task<int> RunAsync(string[] args)
    {
        var config = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        if (args is ["seed", var file, "demo" or "load"])
        {
            await SeedAsync(file, args[2] == "load", config);
            return 0;
        }
        if (args is ["load", var url] && Uri.TryCreate(url, UriKind.Absolute, out var origin)
            && origin.IsLoopback && origin.Scheme == Uri.UriSchemeHttp && origin.AbsolutePath == "/")
            return await MeasureAsync(origin, config);
        if (args is ["check-pc", var manifest, var database])
            return await CheckPcAsync(manifest, database);

        Console.Error.WriteLine("do-an seed <db> demo|load   |   do-an load http://127.0.0.1:<port>   |   do-an check-pc <manifest> <db>");
        return 2;
    }

    private static async Task<int> CheckPcAsync(string manifest, string database)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
            builder.Configuration["PcBuilder:Manifest"] = Path.GetFullPath(manifest);
            var catalog = new PcBuilderCatalog(builder.Configuration, builder.Environment);
            if (!catalog.Enabled || catalog.Presets.Length == 0)
                throw new InvalidOperationException("Hồ sơ chưa có cấu hình mở bán.");

            var connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.GetFullPath(database), Mode = SqliteOpenMode.ReadOnly, Pooling = false,
            };
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection.ToString()).Options;
            await using var db = new AppDbContext(options);
            await catalog.PrepareAsync(db);
            Console.WriteLine($"Hồ sơ đạt kiểm tra dữ liệu. {catalog.Parts.Count} linh kiện, {catalog.Presets.Length} cấu hình.");
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            JsonException or InvalidOperationException or SqliteException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static string Required(IConfiguration config, string key) =>
        config[key] ?? throw new InvalidOperationException($"Thiếu cấu hình {key}.");

    private static async Task SeedAsync(string file, bool load, IConfiguration config)
    {
        Required(config, "DemoAccounts:AdminPassword");
        Required(config, "DemoAccounts:CustomerPassword");
        config["DemoAccounts:Enabled"] = "true";

        var path = Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (File.Open(path, FileMode.CreateNew)) { }
        var services = new ServiceCollection();
        services.AddSingleton(config);
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false
        }.ToString()));
        services.AddIdentityCore<ApplicationUser>(options =>
        {
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;
        }).AddRoles<IdentityRole>().AddEntityFrameworkStores<AppDbContext>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await SeedData.InitializeAsync(scope.ServiceProvider);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var orders = await db.Orders.OrderBy(o => o.Id).ToListAsync();
        if (orders.Count == 0)
            throw new InvalidOperationException("Tài khoản demo chưa được tạo. Hãy dùng mật khẩu có ít nhất 6 ký tự, gồm chữ thường và chữ số.");

        var now = DateTime.Now;
        foreach (var voucher in await db.Vouchers.ToListAsync())
            voucher.NgayHetHan = now.Date.AddDays(45);
        foreach (var sale in await db.FlashSales.ToListAsync())
            sale.KetThuc = now.Date.AddDays(2);

        if (load)
        {
            var original = await db.Products.Include(p => p.Images).OrderBy(p => p.Id).ToListAsync();
            for (var number = original.Count; number < 300; number++)
            {
                var sample = original[number % original.Count];
                db.Products.Add(new Product
                {
                    Ten = $"Thiết bị đo tải {number + 1:D3}", Gia = sample.Gia, GiaKhuyenMai = sample.GiaKhuyenMai,
                    CategoryId = sample.CategoryId, BrandId = sample.BrandId, TonKho = 20, NgayTao = now.AddDays(-number % 30),
                    Images = [new ProductImage { Url = sample.AnhDaiDien, LaAnhChinh = true }]
                });
            }
            await db.SaveChangesAsync();
            var products = await db.Products.OrderBy(p => p.Id).ToListAsync();
            var statuses = OrderStatus.Timeline.Append(OrderStatus.DaHuy).ToArray();
            for (var number = orders.Count; number < 2000; number++)
            {
                var product = products[number % products.Count];
                var status = statuses[number % statuses.Length];
                db.Orders.Add(new Order
                {
                    UserId = orders[0].UserId, TrangThai = status, NgayDat = now.AddHours(-number % 720),
                    DiaChiGiao = $"Khách đo tải {number:D4}, 0900000000, Địa chỉ mẫu",
                    TongTien = product.GiaBan, DaThanhToan = status == OrderStatus.DaGiao,
                    ChiTiet = [new OrderDetail { ProductId = product.Id, SoLuong = 1, DonGia = product.GiaBan, GiaGoc = product.Gia }]
                });
            }
        }
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        Console.WriteLine($"{path} | {await db.Products.CountAsync()} sản phẩm | {await db.Orders.CountAsync()} đơn");
    }

    private static async Task<int> MeasureAsync(Uri origin, IConfiguration config)
    {
        string[] routes =
        [
            "/Products?NhuCau=chup-anh&GiaDen=15000000&SapXep=gia-tang",
            "/Products/Details/1", "/Admin/Dashboard", "/Admin/Orders?trangThai=cho-xu-ly"
        ];
        var start = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var warmed = 0;
        var sessions = routes.SelectMany(route => Enumerable.Range(0, 5).Select(async _ =>
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                BaseAddress = origin, Timeout = TimeSpan.FromSeconds(10)
            };
            if (route.StartsWith("/Admin/", StringComparison.Ordinal))
                await LoginAsync(http, config);
            using (var warm = await http.GetAsync(route))
                warm.EnsureSuccessStatusCode();
            if (Interlocked.Increment(ref warmed) == 20) ready.SetResult();
            var begins = await start.Task;
            var times = new List<double>();
            var failed = 0;
            var serverErrors = 0;
            while (Stopwatch.GetElapsedTime(begins).TotalSeconds < 180)
            {
                var sent = Stopwatch.GetTimestamp();
                try
                {
                    using var response = await http.GetAsync(route);
                    if (response.StatusCode == HttpStatusCode.OK)
                        times.Add(Stopwatch.GetElapsedTime(sent).TotalMilliseconds);
                    else
                    {
                        failed++;
                        if ((int)response.StatusCode >= 500) serverErrors++;
                    }
                }
                catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
                {
                    failed++;
                }
            }
            return (route, times, failed, serverErrors);
        })).ToArray();
        var pending = await Task.WhenAny(sessions.Select(task => (Task)task).Append(ready.Task));
        await pending;
        start.SetResult(Stopwatch.GetTimestamp());
        Console.WriteLine("20 phiên HTTP, 180 giây, 5 phiên mỗi tuyến.");
        var passed = true;
        foreach (var group in (await Task.WhenAll(sessions)).GroupBy(result => result.route))
        {
            var times = group.SelectMany(result => result.times).Order().ToArray();
            var failed = group.Sum(result => result.failed);
            var serverErrors = group.Sum(result => result.serverErrors);
            var p95 = times.Length > 0 ? times[(int)Math.Ceiling(times.Length * .95) - 1] : double.PositiveInfinity;
            Console.WriteLine(FormattableString.Invariant($"{group.Key} | 200={times.Length} | p95={p95:F1} ms | lỗi={failed} | 5xx={serverErrors}"));
            passed &= failed == 0 && p95 <= 500;
        }
        return passed ? 0 : 1;
    }

    private static async Task LoginAsync(HttpClient http, IConfiguration config)
    {
        var page = await http.GetStringAsync("/Account/Login");
        var token = Regex.Match(page, """name="__RequestVerificationToken"[^>]+value="([^"]+)""");
        if (!token.Success) throw new InvalidOperationException("Không tìm thấy mã xác thực biểu mẫu đăng nhập.");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = config["DemoAccounts:AdminEmail"] ?? "admin@techzone.vn",
            ["MatKhau"] = Required(config, "DemoAccounts:AdminPassword"),
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token.Groups[1].Value)
        });
        using var response = await http.PostAsync("/Account/Login", form);
        if (response.StatusCode != HttpStatusCode.Redirect)
            throw new InvalidOperationException("Đăng nhập tài khoản quản trị demo thất bại.");
    }
}
