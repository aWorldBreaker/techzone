using Microsoft.AspNetCore.Mvc;
using TechZone.Models;
using TechZone.Services;

namespace TechZone.Controllers;

[Route("rap-pc")]
public sealed class PcBuilderController(PcBuilder builder, PcBuilderCatalog catalog) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? mau, string? cauHinh, bool batDau, CancellationToken cancellationToken)
    {
        if (!catalog.Enabled) return NotFound();
        Prepare();
        var preset = catalog.Presets.FirstOrDefault(p => p.Code == mau);
        var codes = cauHinh is { Length: > 0 and <= 327 } ? cauHinh.Split(',') : null;
        var notice = mau is not null && preset is null || cauHinh is not null && codes?.Length != PcCompatibility.Slots.Length
            ? "Liên kết cấu hình không còn hợp lệ. Bạn có thể ráp một bộ mới." : null;
        if (codes?.Length != PcCompatibility.Slots.Length)
            codes = preset?.Parts ?? (batDau || notice is not null ? null : catalog.Presets.FirstOrDefault()?.Parts);
        var active = mau == "kiem-tra-gpu" ? "gpu" : null;
        return View(await builder.PreviewAsync(codes ?? new string?[PcCompatibility.Slots.Length], active,
            HttpContext.Session.Id, notice, cancellationToken));
    }

    [HttpPost("kiem-tra")]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = 16, ValueLengthLimit = 6_000)]
    public async Task<IActionResult> Inspect(PcBuildInput input, CancellationToken cancellationToken)
    {
        if (!catalog.Enabled) return NotFound();
        Prepare();
        var view = await builder.PreviewAsync(input.Codes(), input.ActiveSlot, HttpContext.Session.Id, null, cancellationToken);
        return Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase)
            ? Json(view) : View("Index", view);
    }

    [HttpPost("them-vao-gio")]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = 16, ValueLengthLimit = 6_000)]
    public async Task<IActionResult> Add(PcBuildInput input, CancellationToken cancellationToken)
    {
        if (!catalog.Enabled) return NotFound();
        Prepare();
        var (added, view) = await builder.AddAsync(input, HttpContext.Session, cancellationToken);
        if (!added)
        {
            Response.StatusCode = StatusCodes.Status409Conflict;
            return View("Index", view);
        }
        TempData["Success"] = "Đã thêm cả cấu hình PC vào giỏ hàng.";
        return RedirectToAction("Index", "Cart");
    }

    private void Prepare()
    {
        Response.Headers.CacheControl = "no-store";
        if (HttpContext.Session.GetString("TechZone.PcBuilder") is null)
            HttpContext.Session.SetString("TechZone.PcBuilder", "1");
    }
}
