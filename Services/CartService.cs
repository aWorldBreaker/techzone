using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TechZone.Data;
using TechZone.Models;

namespace TechZone.Services;

/// <summary>
/// Gio hang session: dung duoc cho ca khach vang lai (chua dang nhap).
/// Luu List&lt;CartLine&gt; dang JSON trong ISession, doc san pham tu DB moi lan
/// hien thi nen gia/ton kho luon moi nhat, khong khoa gia cu trong session.
/// </summary>
public class CartService
{
    private const string SessionKey = "TechZone.Cart";
    private const string PcBuildOperationsKey = "TechZone.PcBuildOperations";
    private readonly IHttpContextAccessor _http;
    private readonly AppDbContext _db;
    private readonly VoucherService _voucher;
    private readonly PriceCalculationService _gia;

    public CartService(IHttpContextAccessor http, AppDbContext db, VoucherService voucher,
        PriceCalculationService gia)
    {
        _http = http;
        _db = db;
        _voucher = voucher;
        _gia = gia;
    }

    private ISession Session => _http.HttpContext!.Session;

    /// <summary>UserId hien tai (null neu khach vang lai) — de kiem tra voucher theo hang thanh vien.</summary>
    private string? LayUserId()
    {
        var ten = _http.HttpContext?.User.Identity?.Name;
        if (string.IsNullOrEmpty(ten)) return null;
        return _db.Users.FirstOrDefault(u => u.UserName == ten)?.Id;
    }

    public List<CartLine> GetLines()
    {
        var json = Session.GetString(SessionKey);
        return string.IsNullOrEmpty(json)
            ? new List<CartLine>()
            : JsonSerializer.Deserialize<List<CartLine>>(json) ?? new List<CartLine>();
    }

    private void Save(List<CartLine> lines) =>
        Session.SetString(SessionKey, JsonSerializer.Serialize(lines));

    private sealed record PcBuildOperation(Guid Id, DateTimeOffset Expires);

    private PcBuildOperation[] PcBuildOperations() => Session.GetString(PcBuildOperationsKey) is { } saved
        ? JsonSerializer.Deserialize<PcBuildOperation[]>(saved) ?? [] : [];

    public bool HasPcBuildOperation(Guid operation) => PcBuildOperations().Any(saved => saved.Id == operation);

    public void SavePcBuild(List<CartLine> lines, Guid operation, DateTimeOffset expires)
    {
        var now = DateTimeOffset.UtcNow;
        var operations = PcBuildOperations().Where(saved => saved.Expires > now)
            .Append(new PcBuildOperation(operation, expires)).ToArray();
        Save(lines);
        Session.SetString(PcBuildOperationsKey, JsonSerializer.Serialize(operations));
    }

    public void Add(int productId, int? variantId, int soLuong)
    {
        var lines = GetLines();
        AddLine(lines, productId, variantId, soLuong);
        Save(lines);
    }

    private static CartLine AddLine(List<CartLine> lines, int productId, int? variantId, int soLuong)
    {
        var line = lines.FirstOrDefault(l => l.ProductId == productId && l.VariantId == variantId);
        if (line is null)
        {
            line = new CartLine { ProductId = productId, VariantId = variantId };
            lines.Add(line);
        }
        line.SoLuong += soLuong;
        return line;
    }

    internal async Task<string?> AddNeedBundleAsync(ProductNeed need,
        (int ProductId, int? VariantId) main, (int ProductId, int? VariantId) accessory,
        decimal budget, CancellationToken cancellationToken)
    {
        var ids = new[] { main.ProductId, accessory.ProductId };
        var products = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Include(p => p.Category).Include(p => p.Variants).ToDictionaryAsync(p => p.Id, cancellationToken);
        if (!products.TryGetValue(main.ProductId, out var mainProduct) || !need.CategorySlugs.Contains(mainProduct.Category.Slug) ||
            !products.TryGetValue(accessory.ProductId, out var accessoryProduct) || accessoryProduct.Category.Slug != need.Accessory.Slug)
            return "Một món trong bộ không còn phù hợp với nhu cầu này. Hãy chọn lại bộ.";

        await Session.LoadAsync(cancellationToken);
        var lines = GetLines();
        var now = DateTime.Now;
        var total = 0m;
        foreach (var (product, variantId) in new[] { (mainProduct, main.VariantId), (accessoryProduct, accessory.VariantId) })
        {
            var variant = product.Variants.FirstOrDefault(v => v.Id == variantId);
            if (variant is null && (variantId.HasValue || product.Variants.Count > 0))
                return $"Phiên bản đã chọn của {product.Ten} không còn hợp lệ. Hãy chọn lại bộ.";

            var inCart = lines.Where(line => line.ProductId == product.Id).ToArray();
            var quantity = inCart.Sum(line => (long)line.SoLuong) + 1;
            if (quantity > product.TonKho)
                return $"{product.Ten} chỉ còn {product.TonKho} sản phẩm trong kho. Hãy kiểm tra giỏ hàng hoặc chọn món khác.";

            var selected = AddLine(lines, product.Id, variantId, 1);
            var price = await _gia.TinhGiaAsync(product, variant?.GiaThem ?? 0m, selected.SoLuong, now);
            if (price.FlashSaleId is { } saleId && quantity > price.FlashSaleRemaining)
            {
                long saleQuantity = selected.SoLuong;
                foreach (var other in inCart.Where(line => line != selected))
                {
                    // Phụ thu phiên bản không ảnh hưởng đến lượt Flash Sale áp dụng.
                    var otherPrice = await _gia.TinhGiaAsync(product, 0m, other.SoLuong, now);
                    if (otherPrice.FlashSaleId == saleId)
                        saleQuantity += other.SoLuong;
                }
                if (saleQuantity > price.FlashSaleRemaining)
                    return $"{product.Ten} không còn đủ suất Flash Sale cho các phiên bản trong giỏ. Hãy điều chỉnh giỏ hoặc chọn món khác.";
            }
            total += price.DonGia;
        }

        if (total > budget)
        {
            var amount = total.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"));
            return $"Tạm tính hai món hiện là {amount}đ, vượt ngân sách. Hãy chọn lại bộ hoặc tăng ngân sách.";
        }

        cancellationToken.ThrowIfCancellationRequested();
        Save(lines);
        await Session.CommitAsync(cancellationToken);
        return null;
    }

    public void UpdateSoLuong(int productId, int? variantId, int soLuong)
    {
        var lines = GetLines();
        var line = lines.FirstOrDefault(l => l.ProductId == productId && l.VariantId == variantId);
        if (line is null) return;
        if (soLuong <= 0) lines.Remove(line);
        else line.SoLuong = soLuong;
        Save(lines);
    }

    public void Remove(int productId, int? variantId)
    {
        var lines = GetLines();
        lines.RemoveAll(l => l.ProductId == productId && l.VariantId == variantId);
        Save(lines);
    }

    public void Clear() => Session.Remove(SessionKey);

    public int Count() => GetLines().Sum(l => l.SoLuong);

    /// <summary>
    /// Tinh giam gia theo ma voucher qua VoucherService (nhom B): kiem tra
    /// han, luot dung, don toi thieu, hang/danh muc/hang thanh vien, freeship.
    /// Khong hop le thi giam 0, khong bao loi (loi chi tiet hien o ApDungVoucher).
    /// </summary>
    public async Task TinhGiamGiaAsync(CartViewModel vm, string? ma)
    {
        if (string.IsNullOrWhiteSpace(ma)) return;
        var ketQua = await _voucher.KiemTraAsync(ma, LayUserId(), vm.TamTinh, vm.Lines);
        if (!ketQua.HopLe) return;
        vm.MaVoucher = ma.Trim().ToUpper();
        vm.GiamGia = ketQua.GiamGia;
        vm.FreeShip = ketQua.FreeShip;
    }

    /// <summary>
    /// Áp TOÀN BỘ ưu đãi lên giỏ bằng CÙNG 1 hàm tính tổng với checkout
    /// (PriceCalculationService.TinhTongDonAsync — P1, 2026-11-06): voucher +
    /// combo + giảm hạng 2% + freeship hạng Vàng. Trước đây giỏ chỉ gọi
    /// TinhGiamGiaAsync (voucher) nên khách Vàng thấy tổng giỏ cao hơn
    /// checkout đúng 2% tạm tính (vd 12.490.000đ vs 12.230.200đ).
    /// Trả về KetQuaTongDon để controller lấy tên hạng / lỗi voucher-combo.
    /// </summary>
    public async Task<KetQuaTongDon> ApDungUuDaiDayDuAsync(CartViewModel vm,
        string? maVoucher, int? comboId, DateTime? thoiDiem = null) =>
        await _gia.ApDungVaoGioHangAsync(vm, LayUserId(), maVoucher, 0, comboId, thoiDiem);

    public async Task<CartViewModel> GetViewModelAsync()
    {
        var lines = GetLines();
        var vm = new CartViewModel();
        foreach (var line in lines)
        {
            var product = await _db.Products
                .Include(p => p.Images)
                .FirstOrDefaultAsync(p => p.Id == line.ProductId);
            if (product is null) continue;
            var variant = line.VariantId is null ? null
                : await _db.ProductVariants.FindAsync(line.VariantId);
            // Gia hien thi = gia thuc tra (Sprint 2 — B-5): qua
            // PriceCalculationService, giong het gia checkout se thu.
            // Chi DOC gia — them vao gio / xem gio KHONG tru quota
            // (DaBan/LuotBan chi ghi khi dat hang, xem CheckoutService).
            var gia = await _gia.TinhGiaAsync(product.Id,
                variant?.GiaThem ?? 0, line.SoLuong);
            vm.Lines.Add(new CartLineViewModel
            {
                Product = product,
                Variant = variant,
                SoLuong = line.SoLuong,
                DonGia = gia.DonGia,
                GiaGoc = gia.GiaGoc,
                TenKhuyenMai = gia.TenKhuyenMai
            });
        }
        return vm;
    }
}
