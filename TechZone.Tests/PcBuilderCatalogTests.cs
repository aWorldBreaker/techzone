using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using TechZone.Data;
using TechZone.Models;
using TechZone.Services;

namespace TechZone.Tests;

public class PcBuilderCatalogTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DemoCatalog_ReusesExistingSkuAndSeedsMissingPartsOnce(bool hasGpu)
    {
        var root = ProjectRoot();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = root,
            WebRootPath = Path.Combine(root, "wwwroot"),
            EnvironmentName = Environments.Development,
        });
        builder.Configuration["PcBuilder:DemoCatalog"] = "true";
        var catalog = new PcBuilderCatalog(builder.Configuration, builder.Environment);

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var category = new Category { Ten = "Linh kiện PC", Slug = "linh-kien-pc" };
        var ssd = new Product
        {
            Ten = "SSD Samsung 980 PRO 1TB NVMe", Gia = 3_190_000, TonKho = 28,
            Brand = new Brand { Ten = "Samsung" }, Category = category,
        };
        var gpu = new Product
        {
            Ten = "ASUS Dual GeForce RTX 4060 OC 8GB", Gia = 8_990_000, TonKho = 8,
            Brand = new Brand { Ten = "ASUS" }, Category = category,
        };
        db.Products.Add(ssd);
        if (hasGpu) db.Products.Add(gpu);
        await db.SaveChangesAsync();

        await catalog.PrepareAsync(db);
        await catalog.PrepareAsync(db);

        Assert.Equal(catalog.Parts.Count, await db.Products.CountAsync());
        Assert.Equal(ssd.Id, catalog.Parts["980-pro"].ProductId);
        Assert.Null(catalog.Parts["980-pro"].VariantId);
        var selectedGpu = catalog.Parts["dual-4060"];
        if (hasGpu)
        {
            Assert.Equal(gpu.Id, selectedGpu.ProductId);
            Assert.Null(selectedGpu.VariantId);
            var existing = await db.Products.AsNoTracking().SingleAsync(p => p.Id == gpu.Id);
            Assert.Equal(8_990_000, existing.Gia);
            Assert.Equal(8, existing.TonKho);
        }
        else
        {
            var variant = await db.ProductVariants.SingleAsync(v => v.Id == selectedGpu.VariantId);
            Assert.Equal(selectedGpu.ProductId, variant.ProductId);
            Assert.Equal("Dual OC / 8 GB", variant.TenBienThe);
        }
    }

    private static string ProjectRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TechZone.csproj")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Không tìm thấy TechZone.csproj.");
    }
}
