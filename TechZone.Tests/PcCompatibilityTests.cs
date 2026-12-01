using TechZone.Models;
using TechZone.Services;

namespace TechZone.Tests;

public class PcCompatibilityTests
{
    private static Dictionary<PcSlot, PcPart> Build() => new()
    {
        [PcSlot.Case] = Part(PcSlot.Case, new PcSpecs { BoardForms = ["mATX"], ExpansionSlots = 4,
            GpuLimitMm = 355, GpuFront360LimitMm = 300, CoolerLimitMm = 170, PsuLimitMm = 150, FrontRadiatorSize = 360 }),
        [PcSlot.Board] = Part(PcSlot.Board, new PcSpecs { Form = "mATX", Socket = "AM5", CpuCodes = ["cpu"],
            CpuMinimumBios = new() { ["cpu"] = "1.18" }, VerifiedBios = "1.21", PcieX16 = true,
            MemoryType = "DDR5", MemorySlots = 4, MemoryGigabytes = 128, StorageInterface = "NVMe", StorageLengths = [2280], Eps8 = 1 }),
        [PcSlot.Cpu] = Part(PcSlot.Cpu, new PcSpecs { Socket = "AM5" }),
        [PcSlot.Memory] = Part(PcSlot.Memory, new PcSpecs { MemoryType = "DDR5", MemorySlots = 2, MemoryGigabytes = 32 }),
        [PcSlot.Gpu] = Part(PcSlot.Gpu, new PcSpecs { LengthMm = 320, ExpansionSlots = 3, Watts = 700, Pcie8 = 2 }),
        [PcSlot.Storage] = Part(PcSlot.Storage, new PcSpecs { StorageInterface = "NVMe", StorageSize = 2280 }),
        [PcSlot.Psu] = Part(PcSlot.Psu, new PcSpecs { Form = "ATX", LengthMm = 140, Watts = 850, Pcie8 = 3, Eps8 = 2, Atx24 = true }),
        [PcSlot.Cooler] = Part(PcSlot.Cooler, new PcSpecs { Form = "air", CoolerSockets = ["AM5"], HeightMm = 152 }),
    };

    private static PcPart Part(PcSlot slot, PcSpecs specs) => new()
    {
        Code = PcCompatibility.Key(slot), Sku = PcCompatibility.Key(slot), Name = PcCompatibility.Label(slot), Brand = "Thử",
        Slot = slot, Source = "https://example.test", Asset = "test", Summary = "", Specs = specs,
    };

    [Theory]
    [InlineData(320, "conflict", -20)]
    [InlineData(300, "verify", 0)]
    [InlineData(280, "compatible", 20)]
    public void RadiatorFront_UsesPublishedClearanceOnce(int gpuLength, string expectedStatus, int remaining)
    {
        var parts = Build();
        Assert.Equal(35m, PcCompatibility.Evaluate(parts, true).GpuClearance?.RemainingMm);
        parts[PcSlot.Cooler] = Part(PcSlot.Cooler, new PcSpecs { Form = "front", FrontRadiatorSize = 360, CoolerSockets = ["AM5"] });
        parts[PcSlot.Gpu] = parts[PcSlot.Gpu] with { Specs = parts[PcSlot.Gpu].Specs with { LengthMm = gpuLength } };
        var fit = PcCompatibility.Evaluate(parts, true);
        Assert.Equal(expectedStatus, fit.Status);
        Assert.Equal(300m, fit.GpuClearance?.AvailableMm);
        Assert.Equal((decimal)remaining, fit.GpuClearance?.RemainingMm);
        if (remaining < 0)
            Assert.Contains(fit.Checks, check => check.Code == "gpu-length" && check.Message.Contains("20 mm"));
    }

    [Fact]
    public void RadiatorTooLarge_DoesNotReuseIncorrectGpuLimit()
    {
        var parts = Build();
        parts[PcSlot.Case] = parts[PcSlot.Case] with { Specs = parts[PcSlot.Case].Specs with { FrontRadiatorSize = 240 } };
        parts[PcSlot.Cooler] = Part(PcSlot.Cooler, new PcSpecs { Form = "front", FrontRadiatorSize = 360, CoolerSockets = ["AM5"] });
        var fit = PcCompatibility.Evaluate(parts, true);
        Assert.Equal("conflict", fit.Status);
        Assert.Contains(fit.Checks, check => check.Code == "radiator-front");
        Assert.Null(fit.GpuClearance);
    }

    [Theory]
    [InlineData("1.17", "conflict")]
    [InlineData(null, "verify")]
    [InlineData("1.18", "compatible")]
    public void Bios_BlocksOldOrUnverifiedVersion(string? version, string expectedStatus)
    {
        var parts = Build();
        parts[PcSlot.Board] = parts[PcSlot.Board] with { Specs = parts[PcSlot.Board].Specs with { VerifiedBios = version } };
        var fit = PcCompatibility.Evaluate(parts, true);
        Assert.Equal(expectedStatus, fit.Status);
        if (expectedStatus != "compatible")
            Assert.Contains(fit.Checks, check => check.Code == "cpu-bios" && check.Message.Contains("1.18"));
    }

    [Fact]
    public void WrongSocketRamAndStorage_AreReportedAlongsidePower()
    {
        var parts = Build();
        parts[PcSlot.Cpu] = Part(PcSlot.Cpu, new PcSpecs { Socket = "AM4" });
        parts[PcSlot.Memory] = Part(PcSlot.Memory, new PcSpecs { MemoryType = "DDR4", MemorySlots = 2, MemoryGigabytes = 32 });
        parts[PcSlot.Storage] = Part(PcSlot.Storage, new PcSpecs { StorageInterface = "SATA", StorageSize = 2242 });
        parts[PcSlot.Psu] = parts[PcSlot.Psu] with { Specs = parts[PcSlot.Psu].Specs with { Pcie8 = 1, Eps8 = 0, Watts = 650 } };
        var fit = PcCompatibility.Evaluate(parts, true);
        Assert.Equal("conflict", fit.Status);
        foreach (var code in new[] { "cpu-socket", "ram-type", "ssd-slot", "gpu-power", "board-power", "cooler-socket" })
            Assert.Contains(fit.Checks, check => check.Code == code && check.Status == "conflict");
    }

    [Fact]
    public void MissingSelectionAndMissingDimensions_StayDistinct()
    {
        var parts = Build();
        var gpu = parts[PcSlot.Gpu];
        parts.Remove(PcSlot.Gpu);
        Assert.Equal("incomplete", PcCompatibility.Evaluate(parts, true).Status);
        parts[PcSlot.Gpu] = gpu with { Specs = gpu.Specs with { LengthMm = null } };
        var fit = PcCompatibility.Evaluate(parts, true);
        Assert.Equal("verify", fit.Status);
        Assert.Null(fit.GpuClearance);
    }

    [Theory]
    [InlineData(null, "verify")]
    [InlineData(false, "conflict")]
    public void GpuPowerCable_KeepsMechanicalClearanceAndCableVerificationDistinct(bool? cableFits, string status)
    {
        var fit = PcCompatibility.Evaluate(Build(), cableFits);
        Assert.Equal(status, fit.Status);
        Assert.Equal(35m, fit.GpuClearance?.RemainingMm);
        Assert.Contains(fit.Checks, check => check.Code == "gpu-power-cable-clearance" && check.Status == status);
    }
}
