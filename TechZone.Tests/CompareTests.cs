using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TechZone.Controllers;
using TechZone.Data;
using TechZone.Models;
using TechZone.Services;

namespace TechZone.Tests;

public class CompareTests
{
    [Fact]
    public async Task SoSanh_GiuPhienBan_TachDanhMucVaBoIdCu()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var phones = new Category { Ten = "Điện thoại", Slug = "dien-thoai" };
        var headphones = new Category { Ten = "Tai nghe", Slug = "tai-nghe" };
        var brand = new Brand { Ten = "Hãng thử" };
        Product Phone(string name) => new() { Ten = name, Category = phones, Brand = brand, Gia = 10_000_000, TonKho = 5 };
        var first = Phone("Điện thoại A");
        first.GiaKhuyenMai = 9_000_000;
        var baseVariant = new ProductVariant { TenBienThe = "256GB", Rom = "256GB" };
        var selectedVariant = new ProductVariant { TenBienThe = "512GB", Rom = "512GB", GiaThem = 2_000_000 };
        first.Variants = [baseVariant, selectedVariant];
        var second = Phone("Điện thoại B");
        var invalidVariant = new ProductVariant { TenBienThe = "Màu xám" };
        second.Variants = [invalidVariant];
        var third = Phone("Điện thoại C");
        var fourth = Phone("Điện thoại D");
        var audio = new Product { Ten = "Tai nghe thử", Category = headphones, Brand = brand, Gia = 600_000, TonKho = 5 };
        db.Products.AddRange(first, second, third, fourth, audio);
        await db.SaveChangesAsync();

        var session = new TestSession();
        session.SetString("TechZone.Compare", $"[{second.Id},999999]");
        var http = new DefaultHttpContext { Session = session };
        var loyalty = new LoyaltyService(db);
        var controller = new CompareController(db, new PriceCalculationService(db, new VoucherService(db, loyalty), loyalty))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new TestTempData())
        };

        await controller.Add(first.Id, variantId: baseVariant.Id);
        await controller.Add(first.Id, variantId: selectedVariant.Id);
        await controller.Add(first.Id, variantId: invalidVariant.Id);
        Assert.Contains("Phiên bản", Assert.IsType<string>(controller.TempData["Error"]));
        await controller.Add(first.Id);
        await controller.Add(third.Id);
        await controller.Add(fourth.Id);
        Assert.Contains("đủ 3", Assert.IsType<string>(controller.TempData["Error"]));
        await controller.Add(audio.Id);

        var audioPage = Assert.IsType<ComparePage>(Assert.IsType<ViewResult>(await controller.Index("nghe-nhac")).Model);
        Assert.Equal(audio.Id, Assert.Single(audioPage.Columns).Product.Id);
        Assert.Equal(2, audioPage.Categories.Count);

        var view = Assert.IsType<ViewResult>(await controller.Index(categoryId: phones.Id));
        var board = Assert.IsType<ComparePage>(view.Model);
        Assert.Equal(new[] { second.Id, first.Id, third.Id }, board.Columns.Select(c => c.Product.Id));
        Assert.Equal("chup-anh", board.Need?.Key);
        Assert.Equal(selectedVariant.Id, board.Columns[1].Variant?.Id);
        Assert.Equal("512GB", board.Columns[1].Variant?.Rom);
        Assert.Equal(11_000_000m, board.Columns[1].Price);
        Assert.Equal(12_000_000m, board.Columns[1].ListPrice);

        await controller.Remove(first.Id, "chup-anh", categoryId: phones.Id);
        Assert.DoesNotContain(CompareSelection.Read(session), item => item.ProductId == first.Id);
        await controller.XoaHet(categoryId: phones.Id);
        Assert.Equal(audio.Id, Assert.Single(CompareSelection.Read(session)).ProductId);
        var emptyPhones = Assert.IsType<ComparePage>(Assert.IsType<ViewResult>(await controller.Index(categoryId: phones.Id)).Model);
        Assert.Empty(emptyPhones.Columns);
        Assert.Equal(phones.Id, emptyPhones.Category?.Id);
        await controller.XoaHet();
        Assert.Empty(CompareSelection.Read(session));
    }

    [Fact]
    public void ThongSoCoNhan_DoiChieuTungDongVaGiuMoTaCu()
    {
        var details = ProductSpecs.ComparisonDetails("Giao tiếp: PCIe 4.0 ×4, Đọc tuần tự: Tối đa 7.450 MB/s, Có TRIM");
        Assert.Equal("PCIe 4.0 ×4", details.Fields["giao tiếp"]);
        Assert.Equal("Tối đa 7.450 MB/s", details.Fields["Đọc tuần tự"]);
        Assert.Equal("Có TRIM", details.Notes);
        const string old = "Bluetooth 5.4, chống ồn ANC";
        var legacy = ProductSpecs.ComparisonDetails(old);
        Assert.Empty(legacy.Fields);
        Assert.Equal(old, legacy.Notes);
    }

    private sealed class TestSession : ISession
    {
        private readonly Dictionary<string, byte[]> _values = new();
        public string Id => "compare-test";
        public bool IsAvailable => true;
        public IEnumerable<string> Keys => _values.Keys;
        public void Clear() => _values.Clear();
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Remove(string key) => _values.Remove(key);
        public void Set(string key, byte[] value) => _values[key] = value;
        public bool TryGetValue(string key, [NotNullWhen(true)] out byte[]? value) => _values.TryGetValue(key, out value);
    }

    private sealed class TestTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
