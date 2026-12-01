using System.Globalization;
using TechZone.Models;

namespace TechZone.Services;

public static class PcCompatibility
{
    public static readonly PcSlot[] Slots = Enum.GetValues<PcSlot>();
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static string Key(PcSlot slot) => slot.ToString().ToLowerInvariant();

    public static string Label(PcSlot slot) => slot switch
    {
        PcSlot.Case => "Vỏ máy", PcSlot.Board => "Mainboard", PcSlot.Cpu => "CPU", PcSlot.Memory => "RAM",
        PcSlot.Gpu => "Card đồ họa", PcSlot.Storage => "SSD", PcSlot.Psu => "Nguồn", PcSlot.Cooler => "Tản nhiệt",
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };

    public static PcFit Evaluate(IReadOnlyDictionary<PcSlot, PcPart> parts, bool? gpuPowerCableFits)
    {
        var checks = new List<PcCheck>();
        PcSpecs? Spec(PcSlot slot) => parts.GetValueOrDefault(slot)?.Specs;
        var chassis = Spec(PcSlot.Case);
        var board = Spec(PcSlot.Board);
        var cpu = Spec(PcSlot.Cpu);
        var memory = Spec(PcSlot.Memory);
        var gpu = Spec(PcSlot.Gpu);
        var storage = Spec(PcSlot.Storage);
        var psu = Spec(PcSlot.Psu);
        var cooler = Spec(PcSlot.Cooler);
        PcClearance? clearance = null;

        void Check(string code, bool? fits, string failure, string question, params PcSlot[] slots)
        {
            if (fits != true)
                checks.Add(new PcCheck(code, fits is null ? "verify" : "conflict", fits is null ? question : failure,
                    slots.Select(Key).ToArray()));
        }

        if (chassis is not null && board is not null)
            Check("board-form", Includes(chassis.BoardForms, board.Form), "Mainboard không vừa chuẩn của case.",
                "Cần xác minh chuẩn mainboard của case.", PcSlot.Case, PcSlot.Board);
        if (board is not null && cpu is not null)
        {
            Check("cpu-socket", Same(board.Socket, cpu.Socket), "Socket CPU và mainboard khác nhau.",
                "Cần xác minh socket CPU và mainboard.", PcSlot.Board, PcSlot.Cpu);
            var cpuCode = parts[PcSlot.Cpu].Code;
            var supported = Includes(board.CpuCodes, cpuCode);
            Check("cpu-support", supported, "CPU không có trong danh sách hỗ trợ của mainboard này.",
                "Cần đối chiếu danh sách CPU hỗ trợ của mainboard.", PcSlot.Board, PcSlot.Cpu);
            if (supported == true)
            {
                var minimum = board.CpuMinimumBios?.GetValueOrDefault(cpuCode);
                var biosFits = Version.TryParse(minimum, out var min) && Version.TryParse(board.VerifiedBios, out var installed)
                    ? installed >= min : (bool?)null;
                Check("cpu-bios", biosFits, $"Mainboard cần BIOS {minimum} trở lên cho CPU này.",
                    minimum is null ? "Cần xác minh BIOS tối thiểu cho CPU này."
                        : $"Cần xác nhận mainboard đang bán có BIOS {minimum} trở lên.", PcSlot.Board, PcSlot.Cpu);
            }
        }
        if (board is not null && memory is not null)
        {
            Check("ram-type", Same(board.MemoryType, memory.MemoryType), "RAM khác chuẩn khe nhớ của mainboard.",
                "Cần xác minh chuẩn RAM.", PcSlot.Board, PcSlot.Memory);
            Check("ram-capacity", AtMost(memory.MemorySlots, board.MemorySlots) & AtMost(memory.MemoryGigabytes, board.MemoryGigabytes),
                "Bộ RAM vượt số khe hoặc dung lượng mainboard hỗ trợ.", "Cần xác minh số khe và dung lượng RAM.", PcSlot.Board, PcSlot.Memory);
        }
        if (board is not null && storage is not null)
            Check("ssd-slot", Same(board.StorageInterface, storage.StorageInterface) &
                (storage.StorageSize is { } size && board.StorageLengths is { } lengths ? lengths.Contains(size) : null),
                "Mainboard không hỗ trợ giao tiếp hoặc chiều dài SSD này.", "Cần xác minh khe SSD trên mainboard.", PcSlot.Board, PcSlot.Storage);

        if (cpu is not null && cooler is not null)
            Check("cooler-socket", Includes(cooler.CoolerSockets, cpu.Socket), "Tản nhiệt thiếu ngàm cho socket CPU này.",
                "Cần xác minh ngàm tản nhiệt.", PcSlot.Cpu, PcSlot.Cooler);
        if (chassis is not null && cooler is not null)
        {
            if (cooler.Form == "air")
                Check("air-height", AtMost(cooler.HeightMm, chassis.CoolerLimitMm), "Tản khí vượt chiều cao case cho phép.",
                    "Cần xác minh chiều cao tản khí trong case.", PcSlot.Case, PcSlot.Cooler);
            else
                Check("radiator-front", AtMost(cooler.FrontRadiatorSize, chassis.FrontRadiatorSize),
                    "Case không hỗ trợ kích thước radiator này ở mặt trước.", "Cần xác minh chỗ gắn radiator trước.", PcSlot.Case, PcSlot.Cooler);
        }

        if (gpu is not null && board is not null)
            Check("gpu-pcie", board.PcieX16, "Mainboard thiếu khe PCIe x16 cho GPU.", "Cần xác minh khe PCIe của mainboard.", PcSlot.Board, PcSlot.Gpu);
        if (chassis is not null && gpu is not null)
        {
            Check("gpu-slots", AtMost(gpu.ExpansionSlots, chassis.ExpansionSlots), "GPU chiếm nhiều khe hơn case có thể lắp.",
                "Cần xác minh số khe trống cho GPU.", PcSlot.Case, PcSlot.Gpu);
            var frontRadiator = cooler?.Form == "front";
            var supportedRadiator = !frontRadiator || AtMost(cooler?.FrontRadiatorSize, chassis.FrontRadiatorSize) == true;
            var limit = frontRadiator && cooler?.FrontRadiatorSize == 360 ? chassis.GpuFront360LimitMm :
                frontRadiator ? null : chassis.GpuLimitMm;
            if (supportedRadiator)
            {
                if (gpu.LengthMm is > 0 and { } length && limit is > 0 and { } available)
                {
                    clearance = new PcClearance(length, available);
                    var remaining = clearance.RemainingMm;
                    Check("gpu-length", remaining == 0 ? null : remaining > 0,
                        $"GPU vượt giới hạn {Number(-remaining)} mm{(frontRadiator ? " khi lắp tản trước" : "")}.",
                        "GPU bằng đúng chiều dài giới hạn. Cần kiểm tra khoảng hở khi lắp.", PcSlot.Case, PcSlot.Gpu, PcSlot.Cooler);
                }
                else
                    Check("gpu-length", null, "", "Cần xác minh chiều dài GPU với cách lắp tản đang chọn.", PcSlot.Case, PcSlot.Gpu, PcSlot.Cooler);
            }
        }

        if (psu is not null && chassis is not null)
            Check("psu-fit", Same(psu.Form, "ATX") & AtMost(psu.LengthMm, chassis.PsuLimitMm), "Nguồn không vừa vị trí ATX trong case.",
                "Cần xác minh loại nguồn và chiều dài case hỗ trợ.", PcSlot.Case, PcSlot.Psu);
        if (psu is not null && board is not null)
            Check("board-power", psu.Atx24 & AtMost(board.Eps8, psu.Eps8), "Nguồn thiếu đầu cấp điện cho mainboard.",
                "Cần kiểm tra đầu ATX và EPS của nguồn.", PcSlot.Board, PcSlot.Psu);
        if (psu is not null && gpu is not null)
        {
            Check("gpu-power", AtMost(gpu.Watts, psu.Watts) & AtMost(gpu.Pcie8, psu.Pcie8),
                "Nguồn thiếu công suất hoặc đầu PCIe 8 pin theo yêu cầu GPU.", "Cần kiểm tra công suất và dây nguồn cho GPU.", PcSlot.Gpu, PcSlot.Psu);
            if (chassis is not null && board is not null && gpu.Pcie8 is > 0)
                Check("gpu-power-cable-clearance", gpuPowerCableFits, "Dây nguồn GPU vướng khi đóng tấm hông.",
                    "Cần xác minh khoảng hở cho đầu cắm và dây nguồn GPU khi đóng tấm hông.", PcSlot.Case, PcSlot.Board, PcSlot.Gpu, PcSlot.Psu);
        }

        var status = checks.Any(c => c.Status == "conflict") ? "conflict" :
            parts.Count < Slots.Length ? "incomplete" : checks.Count > 0 ? "verify" : "compatible";
        return new PcFit(status, checks.ToArray(), clearance);
    }

    private static bool? Same(string? left, string? right) => left is null || right is null ? null : left == right;
    private static bool? Includes(string[]? values, string? value) => values is null || value is null ? null : values.Contains(value);
    private static bool? AtMost(decimal? required, decimal? limit) => required is null || limit is null ? null : required <= limit;
    private static string Number(decimal value) => value.ToString("0.##", Vietnamese);
}
