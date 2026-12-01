namespace TechZone.Models;

public enum PcSlot { Case, Board, Cpu, Memory, Gpu, Storage, Psu, Cooler }

public sealed record PcPart
{
    public required string Code { get; init; }
    public required string Sku { get; init; }
    public required string Name { get; init; }
    public required string Brand { get; init; }
    public required PcSlot Slot { get; init; }
    public required string Source { get; init; }
    public required string Asset { get; init; }
    public required string Summary { get; init; }
    public required PcSpecs Specs { get; init; }
    public int? ProductId { get; init; }
    public int? VariantId { get; init; }
    public decimal DemoPrice { get; init; }
    public string? DemoVariant { get; init; }
    public string? DemoCatalogProductName { get; init; }
}

public sealed record PcSpecs
{
    public decimal? LengthMm { get; init; }
    public decimal? WidthMm { get; init; }
    public decimal? HeightMm { get; init; }
    public string? Form { get; init; }
    public string[]? BoardForms { get; init; }
    public string? Socket { get; init; }
    public string[]? CoolerSockets { get; init; }
    public string[]? CpuCodes { get; init; }
    public Dictionary<string, string>? CpuMinimumBios { get; init; }
    public string? VerifiedBios { get; init; }
    public string? MemoryType { get; init; }
    public int? MemorySlots { get; init; }
    public int? MemoryGigabytes { get; init; }
    public string? StorageInterface { get; init; }
    public int[]? StorageLengths { get; init; }
    public int? StorageSize { get; init; }
    public bool? PcieX16 { get; init; }
    public decimal? ExpansionSlots { get; init; }
    public decimal? GpuLimitMm { get; init; }
    public decimal? GpuFront360LimitMm { get; init; }
    public decimal? CoolerLimitMm { get; init; }
    public decimal? PsuLimitMm { get; init; }
    public int? FrontRadiatorSize { get; init; }
    public int? Watts { get; init; }
    public int? Pcie8 { get; init; }
    public int? Eps8 { get; init; }
    public bool? Atx24 { get; init; }
}

public sealed record PcPreset(string Code, string Name, string[] Parts, string? AssemblyRecord = null, bool? GpuPowerCableFits = null);
public sealed record PcManifest(PcPart[] Parts, PcPreset[] Presets);
public sealed record PcCheck(string Code, string Status, string Message, string[] Slots);
public sealed record PcClearance(decimal RequiredMm, decimal AvailableMm)
{
    public decimal RemainingMm => AvailableMm - RequiredMm;
}

public sealed record PcFit(string Status, PcCheck[] Checks, PcClearance? GpuClearance);

public sealed record PcOffer(PcPart Part, int ProductId, int? VariantId, string? VariantName,
    decimal Price, int Stock, string ImageUrl);
public sealed record PcChoice(string Code, string Name, decimal Price, int Stock, string Fit);
public sealed record PcSlotView(string Key, string Label, PcOffer? Selected, PcChoice[] Choices);
public sealed record PcBuildView(bool Demo, PcSlotView[] Slots, PcPreset[] Presets, PcFit Fit,
    decimal Total, string ShareUrl, string? ActiveSlot, string? Quote, string? Notice, string? PurchaseMessage);

public sealed class PcBuildInput
{
    public string? Case { get; set; }
    public string? Board { get; set; }
    public string? Cpu { get; set; }
    public string? Memory { get; set; }
    public string? Gpu { get; set; }
    public string? Storage { get; set; }
    public string? Psu { get; set; }
    public string? Cooler { get; set; }
    public string? ActiveSlot { get; set; }
    public string? Quote { get; set; }

    public string?[] Codes() => [Case, Board, Cpu, Memory, Gpu, Storage, Psu, Cooler];
}
