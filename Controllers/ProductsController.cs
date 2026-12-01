using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TechZone.Data;
using TechZone.Models;
using TechZone.Services;

namespace TechZone.Controllers;

/// <summary>
/// Danh muc + loc dropdown (hang / chip / RAM / dung luong / gia) + sap xep.
/// Loc chip/RAM/dung luong doc tu bang ProductSpecs, khong hard-code.
/// Mo rong nhom A: lich su da xem (session), goi y mua kem, hoi - dap,
/// danh gia kem anh cho Admin duyet.
/// </summary>
public class ProductsController : Controller
{
    private const string SessionDaXem = "TechZone.RecentlyViewed";
    private const int ToiDaDaXem = 8;

    // Goi y mua kem (Sprint 3 — B-7): doc tu bang Combos (combo dang mo,
    // con han, co chua SP nay), khong hard-code Dictionary nhu truoc
    // (AUDIT P2-12). Khong co combo hop le thi fallback nhu cu: SP cung
    // danh muc ban chay nhat. ViewBag.ComboId de form AddCombo gui kem.
    private async Task<(Product? SanPhamKem, Combo? ComboDb)> TimComboAsync(int productId, DateTime now)
    {
        var comboDb = await _db.Combos
            .Include(c => c.Items).ThenInclude(i => i.Product).ThenInclude(p => p.Images)
            .Where(c => c.IsActive && c.BatDau <= now && c.KetThuc >= now
                && c.Items.Any(i => i.ProductId == productId))
            .OrderBy(c => c.Id)
            .FirstOrDefaultAsync();
        var kem = comboDb?.Items
            .Where(i => i.ProductId != productId)
            .OrderBy(i => i.Id)
            .Select(i => i.Product)
            .FirstOrDefault();
        return (kem, comboDb);
    }

    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly PriceCalculationService _gia;

    public ProductsController(AppDbContext db, IWebHostEnvironment env, PriceCalculationService gia)
    {
        _db = db;
        _env = env;
        _gia = gia;
    }

    [HttpGet]
    public async Task<IActionResult> Suggestions(string? tuKhoa, CancellationToken cancellationToken)
    {
        var keyword = tuKhoa?.Trim();
        if (keyword is null or { Length: < 2 or > 200 }) return Json(Array.Empty<object>());

        var matches = (await ProductSearch.FindAsync(_db.Products.AsNoTracking(), keyword, cancellationToken))
            .Take(6).ToArray();
        if (matches.Length == 0) return Json(Array.Empty<object>());

        var ids = matches.Select(p => p.Id).ToArray();
        var images = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).Include(p => p.Images)
            .ToDictionaryAsync(p => p.Id, p => p.AnhDaiDien, cancellationToken);
        return Json(matches.Where(p => images.ContainsKey(p.Id)).Select(p => new
        {
            name = p.Ten,
            category = p.DanhMuc,
            image = images[p.Id],
            url = Url.Action(nameof(Details), new { id = p.Id }),
        }).ToArray());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(ProductAdvisor.RateLimitPolicy)]
    public async Task<IActionResult> TuVan(string? yeuCau, [FromServices] ProductAdvisor advisor,
        CancellationToken cancellationToken)
    {
        var request = yeuCau?.Trim();
        if (request is null or { Length: < 3 or > ProductAdvisor.MaxRequestLength })
        {
            TempData["ProductAdviceNotice"] = $"Nhập nhu cầu mua hàng từ 3 đến {ProductAdvisor.MaxRequestLength} ký tự.";
            return RedirectToAction(nameof(Index), null, null, "tu-van-ai");
        }

        var categories = await _db.Categories.AsNoTracking().OrderBy(c => c.Id).ToListAsync(cancellationToken);
        var (filters, usedAi) = await advisor.FindFiltersAsync(request, categories, cancellationToken);
        if (filters is null)
        {
            TempData["ProductAdviceNotice"] = "Hãy nêu loại sản phẩm, nhu cầu hoặc ngân sách để lọc danh mục.";
            return RedirectToAction(nameof(Index), null, new { TuKhoa = request }, "tu-van-ai");
        }

        TempData["ProductAdviceRequest"] = request;
        TempData["ProductAdviceNotice"] = usedAi ? "Đã áp dụng bộ lọc từ tư vấn AI."
            : "Đã áp dụng bộ lọc theo nhu cầu đã nhận diện.";
        return RedirectToAction(nameof(Index), null, filters, "tu-van-ai");
    }

    public async Task<IActionResult> Index(ProductFilterViewModel filter, CancellationToken cancellationToken = default)
    {
        var scope = _db.Products.AsNoTracking();
        var need = ProductNeed.Find(filter.NhuCau);
        filter.NhuCau = need?.Key;
        if (need is null || filter.CheDoNhuCau is not (ProductFilterViewModel.CheDoMocGia or ProductFilterViewModel.CheDoGhepBo))
        {
            filter.CheDoNhuCau = null;
            filter.MonChinhId = null;
            filter.MonKemId = null;
        }
        var needShopping = filter.CheDoNhuCau is not null && filter.CoNganSach;
        if (filter.CheDoNhuCau is not null && !needShopping)
            filter.GiaDen = null;
        if (need is not null)
            scope = scope.Where(p => need.CategorySlugs.Contains(p.Category.Slug));
        if (filter.CategoryId.HasValue)
            scope = scope.Where(p => p.CategoryId == filter.CategoryId.Value);
        var query = scope;
        if (filter.BrandId.HasValue)
            query = query.Where(p => p.BrandId == filter.BrandId.Value);
        if (!string.IsNullOrWhiteSpace(filter.Chip))
            query = query.Where(p => p.Specs != null && p.Specs.Chip == filter.Chip);
        if (!string.IsNullOrWhiteSpace(filter.Ram))
            query = query.Where(p => (p.Specs != null && p.Specs.Ram == filter.Ram)
                || (needShopping && p.Variants.Any(v => v.Ram == filter.Ram)));
        if (!string.IsNullOrWhiteSpace(filter.DungLuong))
            query = query.Where(p => (p.Specs != null && p.Specs.Rom == filter.DungLuong)
                || (needShopping && p.Variants.Any(v => v.Rom == filter.DungLuong)));
        // GiaTu/GiaDen KHONG loc o DB nua: loc tren GIA HIEU DUNG o memory
        // ben duoi (loc tren GiaBan se loai sai SP dang sale — vd Buds 5
        // GiaBan 1.190.000d nhung thuc tra 1.090.000d phai lot qua
        // GiaDen = 1.100.000d).
        if (!string.IsNullOrWhiteSpace(filter.TuKhoa))
        {
            var matches = await ProductSearch.FindAsync(query, filter.TuKhoa.Trim(), cancellationToken);
            var matchingIds = matches.Select(p => p.Id).ToArray();
            query = query.Where(p => matchingIds.Contains(p.Id));
        }

        var xepTheoGia = filter.SapXep is "gia-tang" or "gia-giam";
        var locTheoGia = filter.GiaTu.HasValue || filter.GiaDen.HasValue;
        var canTinhGiaTruocPhanTrang = xepTheoGia || locTheoGia;
        List<int> idsTrang;
        var now = DateTime.Now;
        if (canTinhGiaTruocPhanTrang)
        {
            // Chỉ đọc cột dùng để tính giá và sắp xếp. Ảnh/đánh giá nạp theo trang.
            var sanPham = await query.Select(p => new Product
            {
                Id = p.Id, Gia = p.Gia, GiaKhuyenMai = p.GiaKhuyenMai,
                NgayTao = p.NgayTao, LuotBan = p.LuotBan, LaNoiBat = p.LaNoiBat,
            }).ToListAsync();
            var gia = await _gia.TinhGiaDanhMucAsync(sanPham, now);
            if (needShopping && need is not null)
            {
                var offers = await LoadNeedShoppingAsync(filter, need, gia, filter.GiaDen!.Value, now, cancellationToken);
                gia = offers.ToDictionary(offer => offer.Product.Id, offer => offer.Price);
                filter.BienTheNhuCau = offers.Where(offer => offer.Variant is not null)
                    .ToDictionary(offer => offer.Product.Id, offer => offer.Variant!);
            }

            var phuHop = sanPham.Where(p =>
                gia.TryGetValue(p.Id, out var price)
                && (!filter.GiaTu.HasValue || price >= filter.GiaTu.Value)
                && (!filter.GiaDen.HasValue || price <= filter.GiaDen.Value));
            var daXep = filter.SapXep switch
            {
                "gia-tang" => phuHop.OrderBy(p => gia[p.Id]).ThenBy(p => p.Id),
                "gia-giam" => phuHop.OrderByDescending(p => gia[p.Id]).ThenBy(p => p.Id),
                "ban-chay" => phuHop.OrderByDescending(p => p.LuotBan).ThenBy(p => p.Id),
                "moi-nhat" => phuHop.OrderByDescending(p => p.NgayTao).ThenBy(p => p.Id),
                _ => phuHop.OrderByDescending(p => p.LaNoiBat).ThenByDescending(p => p.LuotBan).ThenBy(p => p.Id),
            };
            var ids = daXep.Select(p => p.Id).ToList();
            filter.GiaHieuDung = ids.ToDictionary(id => id, id => gia[id]);
            CapNhatTrang(filter, ids.Count);
            idsTrang = ids.Skip((filter.Trang - 1) * ProductFilterViewModel.SoMoiTrang)
                .Take(ProductFilterViewModel.SoMoiTrang).ToList();
        }
        else
        {
            CapNhatTrang(filter, await query.CountAsync());
            var daXep = filter.SapXep switch
            {
                "ban-chay" => query.OrderByDescending(p => p.LuotBan).ThenBy(p => p.Id),
                "moi-nhat" => query.OrderByDescending(p => p.NgayTao).ThenBy(p => p.Id),
                _ => query.OrderByDescending(p => p.LaNoiBat).ThenByDescending(p => p.LuotBan).ThenBy(p => p.Id),
            };
            idsTrang = await daXep.Skip((filter.Trang - 1) * ProductFilterViewModel.SoMoiTrang)
                .Take(ProductFilterViewModel.SoMoiTrang).Select(p => p.Id).ToListAsync();
        }

        var trang = await _db.Products.AsNoTracking().AsSplitQuery()
            .Where(p => idsTrang.Contains(p.Id))
            .Include(p => p.Images).Include(p => p.Category).Include(p => p.Brand)
            .Include(p => p.Specs).Include(p => p.Reviews.Where(r => r.IsApproved))
            .ToDictionaryAsync(p => p.Id);
        filter.KetQua = idsTrang.Where(trang.ContainsKey).Select(id => trang[id]).ToList();
        if (!canTinhGiaTruocPhanTrang)
            filter.GiaHieuDung = await _gia.TinhGiaDanhMucAsync(filter.KetQua, now);

        foreach (var p in filter.KetQua)
        {
            var giaCoBan = filter.GiaHieuDung[p.Id] - (filter.BienTheNhuCau.GetValueOrDefault(p.Id)?.GiaThem ?? 0m);
            if (giaCoBan != p.GiaBan)
                p.GiaKhuyenMai = giaCoBan;
        }

        var categories = _db.Categories.AsNoTracking();
        if (need is not null)
            categories = categories.Where(c => need.CategorySlugs.Contains(c.Slug));
        var brands = _db.Brands.AsNoTracking();
        var specs = _db.ProductSpecs.AsNoTracking();
        if (need is not null || filter.CategoryId.HasValue)
        {
            brands = brands.Where(b => scope.Any(p => p.BrandId == b.Id));
            specs = specs.Where(s => scope.Any(p => p.Id == s.ProductId));
        }
        filter.DanhMuc = await categories.OrderBy(c => c.Ten).ToListAsync();
        filter.ThuongHieu = await brands.OrderBy(b => b.Ten).ToListAsync();
        filter.Chips = await specs
            .Where(s => s.Chip != null).Select(s => s.Chip!).Distinct().OrderBy(c => c).ToListAsync();
        var rams = specs.Select(s => s.Ram);
        var storage = specs.Select(s => s.Rom);
        if (needShopping)
        {
            var variants = _db.ProductVariants.AsNoTracking().Where(v => scope.Any(p => p.Id == v.ProductId));
            rams = rams.Union(variants.Select(v => v.Ram));
            storage = storage.Union(variants.Select(v => v.Rom));
        }
        filter.Rams = await rams.Where(value => value != null && value != "")
            .Select(value => value!).Distinct().OrderBy(value => value).ToListAsync();
        filter.DungLuongs = await storage.Where(value => value != null && value != "")
            .Select(value => value!).Distinct().OrderBy(value => value).ToListAsync();

        var comparisonCategoryId = filter.CategoryId
            ?? (need is not null && filter.DanhMuc.Count == 1 ? filter.DanhMuc[0].Id : (int?)null);
        ViewData["CompareCategoryId"] = comparisonCategoryId;
        var session = HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.ISessionFeature>()?.Session;
        if (session is not null)
        {
            if (filter.GhepBo is { Main: not null, Accessory: not null } && session.GetString("TechZone.NeedBundle") is null)
                session.SetString("TechZone.NeedBundle", "1");
            var picked = CompareSelection.Read(session).Select(p => p.ProductId).ToArray();
            var available = picked.Length == 0 ? [] : await _db.Products.AsNoTracking()
                .Where(p => picked.Contains(p.Id)).Select(p => new { p.Id, p.CategoryId }).ToListAsync();
            ViewData["CompareProductIds"] = available.Select(p => p.Id).ToHashSet();
            ViewData["CompareCount"] = comparisonCategoryId.HasValue
                ? Math.Min(CompareSelection.Limit, available.Count(p => p.CategoryId == comparisonCategoryId))
                : available.Select(p => p.CategoryId).Distinct().Count();
        }
        return View(filter);
    }

    private async Task<List<CompareColumn>> LoadNeedShoppingAsync(ProductFilterViewModel filter, ProductNeed need,
        Dictionary<int, decimal> prices, decimal budget, DateTime now, CancellationToken cancellationToken)
    {
        var ids = prices.Keys.ToArray();
        var includeAccessories = filter.CheDoNhuCau == ProductFilterViewModel.CheDoGhepBo;
        var accessorySlug = need.Accessory.Slug;
        var candidates = await _db.Products.AsNoTracking().AsSplitQuery()
            .Where(p => ids.Contains(p.Id) || (includeAccessories && p.TonKho > 0 && p.Category.Slug == accessorySlug))
            .Include(p => p.Category).Include(p => p.Specs).Include(p => p.Variants).Include(p => p.Images)
            .ToListAsync(cancellationToken);
        var main = NeedShopping.Offers(candidates.Where(p => prices.ContainsKey(p.Id)), prices,
            filter.GiaTu, filter.Ram, filter.DungLuong);
        var inStock = main.Where(offer => offer.Product.TonKho > 0).ToList();

        if (!includeAccessories)
        {
            filter.MocGia = NeedShopping.PriceStep(inStock, budget, need);
            return main;
        }

        var accessories = candidates.Where(p => p.Category.Slug == accessorySlug).ToList();
        var accessoryPrices = await _gia.TinhGiaDanhMucAsync(accessories, now);
        var bundle = NeedShopping.Bundle(inStock, NeedShopping.Offers(accessories, accessoryPrices),
            budget, filter.MonChinhId, filter.MonKemId);
        filter.GhepBo = bundle;
        filter.MonChinhId = bundle.Main?.Product.Id;
        filter.MonKemId = bundle.Accessory?.Product.Id;
        return main;
    }

    private static void CapNhatTrang(ProductFilterViewModel filter, int tongSo)
    {
        filter.TongSo = tongSo;
        filter.TrangYeuCau = filter.Trang;
        filter.TrangVuotGioiHan = filter.TongTrang > 0 && filter.Trang > filter.TongTrang;
        filter.Trang = Math.Clamp(filter.Trang, 1, Math.Max(1, filter.TongTrang));
    }

    public async Task<IActionResult> Details(int id)
    {
        var product = await _db.Products
            .Include(p => p.Images)
            .Include(p => p.Category)
            .Include(p => p.Brand)
            .Include(p => p.Specs)
            .Include(p => p.Variants)
            // Chi hien danh gia Admin da duyet (nhom A); danh gia moi gui
            // IsApproved = false nen khong hien cho toi khi duyet.
            .Include(p => p.Reviews.Where(r => r.IsApproved)).ThenInclude(r => r.User)
            .Include(p => p.FlashSales)
            .FirstOrDefaultAsync(p => p.Id == id);
        if (product is null) return NotFound();

        // SALE-01: gia hien thi tinh qua PriceCalculationService — cung
        // ham, cung thu tu uu tien (FlashSale > slot theo gio > gia goc)
        // nhu Cart/Checkout, so luong mac dinh 1, bien the mac dinh
        // (giaThem = 0). Dung 1 moc `now` cho ca gia lan combo de cung
        // 1 thoi diem thi gia Details == gia Cart/Checkout.
        var now = DateTime.Now;
        var gia = await _gia.TinhGiaAsync(id, 0, 1, now);
        ViewBag.GiaHienThi = gia.DonGia;
        ViewBag.GiaGoc = gia.GiaGoc;
        ViewBag.TenKhuyenMai = gia.TenKhuyenMai;
        ViewBag.FlashSaleApDung = gia.FlashSaleId.HasValue
            ? product.FlashSales.FirstOrDefault(f => f.Id == gia.FlashSaleId.Value)
            : null;

        // Sprint 6 Module 4 — gia hien thi theo tung bien the (de view
        // cap nhat gia ngay khi doi select, khong reload): cung ham
        // TinhGiaAsync nhu khi them gio (DonGia da cong GiaThem, xem
        // PriceCalculationService — DonGia = GiaSale/GiaBan + GiaThem).
        // View chi doc dict nay de gan data-gia; khong doi logic server.
        // QA Phase 4 (fix): GiaGoc de GACH GIA phai la gia niem yet
        // (Model.Gia + GiaThem), KHONG phai TinhGiaAsync.GiaGoc
        // (= GiaBan + GiaThem). Voi SP dang sale, DonGia == GiaGoc
        // (vd Xiaomi flash 12.990.000 == GiaBan) nen JS so `gia <
        // giaGoc` sai → an nham gia gach ma server render dung o
        // Details (nhanh `Model.GiaKhuyenMai.HasValue` → <s>15,990,000đ</s>).
        // Gia niem yet + GiaThem thi dung moi truong hop: co sale thi
        // DonGia < GiaGoc (hien gach), khong sale thi bang nhau (an).
        if (product.Variants.Any())
        {
            var giaTheoVariant = new Dictionary<int, GiaApDungResult>();
            foreach (var v in product.Variants)
            {
                var g = await _gia.TinhGiaAsync(id, v.GiaThem, 1, now);
                giaTheoVariant[v.Id] = g with { GiaGoc = product.Gia + v.GiaThem };
            }
            ViewBag.GiaTheoVariant = giaTheoVariant;
        }

        // Lich su da xem: moi nhat dau, khu trung, toi da 8 (mau CompareController).
        var daXem = LayDaXem();
        daXem.Remove(id);
        daXem.Insert(0, id);
        if (daXem.Count > ToiDaDaXem) daXem = daXem.Take(ToiDaDaXem).ToList();
        HttpContext.Session.SetString(SessionDaXem, JsonSerializer.Serialize(daXem));

        var idDaXemKhac = daXem.Where(x => x != id).Take(4).ToList();
        var sanPhamDaXem = await _db.Products
            .Include(p => p.Images)
            .Include(p => p.Specs)
            // M4-3: _RecentlyViewed dung _ProductCard (tinh sao tu Reviews).
            .Include(p => p.Reviews.Where(r => r.IsApproved))
            .Where(p => idDaXemKhac.Contains(p.Id))
            .ToListAsync();
        // Where khong dam bao thu tu: sap lai theo thu tu da xem.
        ViewBag.RecentlyViewed = idDaXemKhac
            .Select(x => sanPhamDaXem.FirstOrDefault(p => p.Id == x))
            .Where(p => p is not null).Cast<Product>().ToList();

        // Goi y mua kem: theo bang Combos, neu khong co / het hang thi lay
        // san pham cung danh muc ban chay nhat (khac san pham hien tai).
        // ViewBag.ComboGiamGia = so tien giam cua 1 bo (neu co combo).
        Product? combo = null;
        Combo? comboDb = null;
        (combo, comboDb) = await TimComboAsync(id, now);
        // SALE-01: tong bo + giam gia combo tinh qua TinhGiaComboAsync
        // (cung ham checkout dung — gia tung mon lay lai qua TinhGiaAsync
        // nen Flash Sale duoc ap truoc khi giam %). Khong cong GiaBan nua.
        Dictionary<int, decimal>? giaMonCombo = null;
        if (comboDb is not null)
        {
            var linesCombo = comboDb.Items.Select(i => new CartLineViewModel
            {
                Product = i.Product,
                Variant = null,
                SoLuong = i.SoLuong,
            }).ToList();
            var ketQuaCombo = await _gia.TinhGiaComboAsync(comboDb.Id, linesCombo, now);
            if (ketQuaCombo.HopLe)
            {
                ViewBag.ComboTongBo = ketQuaCombo.TongTienBo;
                ViewBag.ComboGiamGia = ketQuaCombo.GiamGia;
                ViewBag.ComboId = comboDb.Id;
                // Gia hien thi tung mon (da ap Flash Sale neu co) de tong
                // cac mon hien thi khop TongTienBo.
                giaMonCombo = new Dictionary<int, decimal>();
                // Sprint 6 Module 4 — danh sach DU mon combo de view render
                // (kem SoLuong tung mon + gia hieu dung tung mon); mon chinh
                // len dau, cac mon kem giu thu tu combo. Tong/giam van lay
                // tu TinhGiaComboAsync o tren — chi doi cach LAY/HIEN mon.
                var comboMon = new List<CartLineViewModel>();
                foreach (var item in comboDb.Items)
                {
                    var g = await _gia.TinhGiaAsync(item.ProductId, 0, item.SoLuong, now);
                    giaMonCombo[item.ProductId] = g.DonGia;
                    comboMon.Add(new CartLineViewModel
                    {
                        Product = item.Product,
                        Variant = null,
                        SoLuong = item.SoLuong,
                        DonGia = g.DonGia,
                        GiaGoc = g.GiaGoc,
                        TenKhuyenMai = g.TenKhuyenMai,
                    });
                }
                // OrderBy on dinh nen cac mon kem giu nguyen thu tu combo.
                ViewBag.ComboMon = comboMon
                    .OrderByDescending(m => m.Product.Id == id)
                    .ToList();
            }
            // Khong hop le (vd Flash Sale cua 1 mon vua het suat): khong
            // set ComboId — form AddCombo se them 2 mon nhu hang thuong,
            // checkout khong ap giam combo; khong hien tong bo sai nhu truoc.
        }
        combo ??= await _db.Products
            .Include(p => p.Images)
            .Where(p => p.CategoryId == product.CategoryId && p.Id != id)
            .OrderByDescending(p => p.LuotBan)
            .FirstOrDefaultAsync();
        ViewBag.Combo = combo;
        if (giaMonCombo is not null)
        {
            ViewBag.ComboGiaChinh = giaMonCombo.TryGetValue(id, out var gc) ? gc : product.GiaBan;
            ViewBag.ComboGiaKem = combo is not null
                && giaMonCombo.TryGetValue(combo.Id, out var gk) ? gk : (decimal?)null;
        }

        // Trang thai yeu thich cua tai khoan dang nhap (neu co).
        var daYeuThich = false;
        if (User.Identity?.IsAuthenticated == true)
        {
            var userId = _db.Users.FirstOrDefault(u => u.UserName == User.Identity.Name)?.Id;
            if (userId is not null)
                daYeuThich = await _db.Wishlists
                    .AnyAsync(w => w.UserId == userId && w.ProductId == id);
        }
        ViewBag.DaYeuThich = daYeuThich;

        // Hoi - dap: Product khong co navigation Questions nen doc rieng
        // tu bang ProductQuestions (kem nguoi hoi + nguoi tra loi).
        ViewBag.CauHoi = await _db.ProductQuestions
            .Include(q => q.User)
            .Include(q => q.NguoiTraLoi)
            .Where(q => q.ProductId == id)
            .OrderByDescending(q => q.NgayHoi)
            .ToListAsync();

        var tuongTu = await _db.Products
            .Include(p => p.Images)
            .Include(p => p.Specs)
            // M4-3: "San pham tuong tu" dung _ProductCard (tinh sao tu Reviews).
            .Include(p => p.Reviews.Where(r => r.IsApproved))
            .Where(p => p.CategoryId == product.CategoryId && p.Id != id)
            .OrderByDescending(p => p.LuotBan)
            .Take(4)
            .ToListAsync();
        ViewBag.TuongTu = tuongTu;

        // Sprint 5 — viewer 3D dung chung: chi SP co trong Product3dModels.Map
        // moi co viewer (Id 1/3/4); SP khac (VD Id 2 iPhone) giu nguyen anh.
        ViewBag.Model3d = Product3dModels.ForProduct(id);
        return View(product);
    }

    private List<int> LayDaXem()
    {
        var json = HttpContext.Session.GetString(SessionDaXem);
        return string.IsNullOrEmpty(json)
            ? new List<int>()
            : JsonSerializer.Deserialize<List<int>>(json) ?? new List<int>();
    }

    // Sprint 4 — QA P1 (audit P1-15): danh gia bat buoc dang nhap (guest
    // khong tao duoc Review UserId null); giong HoiDap ben duoi.
    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DanhGia(int productId, int sao, string? noiDung, IFormFile? anhKem)
    {
        if (sao < 1 || sao > 5) return BadRequest("Sao phai tu 1 den 5.");
        var product = await _db.Products.FindAsync(productId);
        if (product is null) return NotFound();

        // Kiem tra anh kem truoc khi luu: chi nhan anh, toi da 5MB
        // (mau AdminController.ProductForm).
        string? loiAnh = null;
        string? duoiAnh = null;
        if (anhKem is not null && anhKem.Length > 0)
        {
            duoiAnh = Path.GetExtension(anhKem.FileName).ToLowerInvariant();
            var duoiHopLe = new[] { ".jpg", ".jpeg", ".png", ".webp" };
            if (!duoiHopLe.Contains(duoiAnh))
                loiAnh = "Chỉ nhận file ảnh .jpg, .jpeg, .png hoặc .webp.";
            else if (anhKem.Length > 5 * 1024 * 1024)
                loiAnh = "Ảnh tối đa 5MB.";
        }
        if (loiAnh is not null)
        {
            TempData["Error"] = loiAnh;
            return RedirectToAction(nameof(Details), new { id = productId });
        }

        var userId = User.Identity?.IsAuthenticated == true
            ? _db.Users.FirstOrDefault(u => u.UserName == User.Identity.Name)?.Id
            : null;
        var review = new Review
        {
            ProductId = productId,
            UserId = userId,
            Sao = sao,
            NoiDung = string.IsNullOrWhiteSpace(noiDung) ? null : noiDung.Trim(),
            IsApproved = false
        };
        _db.Reviews.Add(review);
        await _db.SaveChangesAsync();

        // Upload anh kem (neu co): ten file Guid duy nhat trong wwwroot/images.
        if (anhKem is not null && anhKem.Length > 0)
        {
            var tenFile = $"{Guid.NewGuid():N}{duoiAnh!}";
            var thuMuc = Path.Combine(_env.WebRootPath, "images");
            Directory.CreateDirectory(thuMuc);
            await using var stream = new FileStream(Path.Combine(thuMuc, tenFile), FileMode.Create);
            await anhKem.CopyToAsync(stream);
            review.ImageUrl = $"/images/{tenFile}";
            await _db.SaveChangesAsync();
        }

        // Tinh lai diem trung binh CHI tu danh gia da duyet.
        var daDuyet = await _db.Reviews
            .Where(r => r.ProductId == productId && r.IsApproved)
            .ToListAsync();
        product.DanhGiaTB = daDuyet.Any() ? Math.Round(daDuyet.Average(r => r.Sao), 1) : 0;
        await _db.SaveChangesAsync();
        TempData["Success"] = "Đánh giá của bạn đang chờ Admin duyệt.";
        return RedirectToAction(nameof(Details), new { id = productId });
    }

    /// <summary>Khach dat cau hoi duoi san pham (nhom A); Admin tra loi (nhom D).</summary>
    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> HoiDap(int productId, string? cauHoi)
    {
        var product = await _db.Products.FindAsync(productId);
        if (product is null) return NotFound();
        if (string.IsNullOrWhiteSpace(cauHoi))
        {
            TempData["Error"] = "Vui lòng nhập câu hỏi.";
            return RedirectToAction(nameof(Details), new { id = productId });
        }
        if (cauHoi.Trim().Length > 1000)
        {
            TempData["Error"] = "Câu hỏi tối đa 1000 ký tự.";
            return RedirectToAction(nameof(Details), new { id = productId });
        }

        var userId = _db.Users.FirstOrDefault(u => u.UserName == User.Identity!.Name)?.Id;
        _db.ProductQuestions.Add(new ProductQuestion
        {
            ProductId = productId,
            UserId = userId,
            CauHoi = cauHoi.Trim()
        });
        await _db.SaveChangesAsync();
        TempData["Success"] = "Câu hỏi của bạn đã được gửi. TechZone sẽ trả lời sớm.";
        return RedirectToAction(nameof(Details), new { id = productId });
    }
}
