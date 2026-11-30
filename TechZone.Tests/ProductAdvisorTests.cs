using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using TechZone.Models;
using TechZone.Services;

namespace TechZone.Tests;

public class ProductAdvisorTests
{
    private static readonly Category Laptop = new() { Id = 2, Slug = "laptop", Ten = "Laptop" };
    private static readonly Category Phone = new() { Id = 1, Slug = "dien-thoai", Ten = "Điện thoại" };

    [Fact]
    public async Task TuVan_DuPhongHieuNhuCauVaKhoangGia()
    {
        var advisor = new ProductAdvisor(NullLogger<ProductAdvisor>.Instance);
        var answer = await advisor.FindFiltersAsync("Laptop làm việc từ 15 triệu đến 20,5 triệu", [Laptop, Phone], default);

        Assert.False(answer.UsedAi);
        Assert.Equal(new ProductAdvisor.Filters(2, "lam-viec", 15_000_000, 20_500_000), answer.Filters);
        Assert.Null((await advisor.FindFiltersAsync("Xin chào", [Laptop, Phone], default)).Filters);
    }

    [Theory]
    [InlineData("""{"categoryId":1,"nhuCau":"chup-anh","giaDen":12000000}""", true)]
    [InlineData("""{"categoryId":1,"nhuCau":"Chụp ảnh & quay video","giaDen":12000000}""", true)]
    [InlineData("""{"giaTu":9000000,"giaDen":12000000}""", true)]
    [InlineData("""{"categoryId":299,"giaDen":5000000}""", false)]
    [InlineData("""{"categoryId":2,"nhuCau":"chup-anh","giaDen":5000000}""", false)]
    [InlineData("""{"categoryId":2,"giaTu":30000000,"giaDen":5000000}""", false)]
    [InlineData("Dữ liệu sai định dạng", false)]
    public async Task TuVan_ChiDungBoLocHopLeTuModel(string json, bool valid)
    {
        using var chat = new StubChat(json);
        var advisor = new ProductAdvisor(NullLogger<ProductAdvisor>.Instance, chat);
        var answer = await advisor.FindFiltersAsync("Điện thoại chụp ảnh dưới 10 triệu", [Laptop, Phone], default);

        Assert.Equal(valid, answer.UsedAi);
        Assert.Equal(new ProductAdvisor.Filters(1, "chup-anh", null, 10_000_000), answer.Filters);
    }

    [Theory]
    [InlineData("""{"rowNumbers":[2]}""", true)]
    [InlineData("""{"rowNumbers":[99,2,2,0,2]}""", true)]
    [InlineData("""{"rowNumbers":[99]}""", false)]
    public async Task TomTat_LayGiaTriTuCungBangSoSanh(string json, bool valid)
    {
        using var chat = new StubChat(json);
        var advisor = new ProductAdvisor(NullLogger<ProductAdvisor>.Instance, chat);
        var a = new Product { Id = 1, Ten = "Máy A", Specs = new ProductSpecs { Chip = "Chip A", Ram = "8 GB" } };
        var b = new Product { Id = 2, Ten = "Máy B", Specs = new ProductSpecs { Chip = "Chip B", Ram = "8 GB" } };
        var page = new ComparePage(
            [new(a, new ProductVariant { Ram = "16 GB" }, 18_000_000m), new(b, null, 19_000_000m)],
            Laptop, [Laptop], ProductNeed.Find("lam-viec"), null);

        var summary = await advisor.SummarizeAsync(page, default);

        Assert.Equal(valid, summary.UsedAi);
        Assert.Equal(valid ? 1 : 2, summary.Highlights.Count);
        var ram = Assert.Single(summary.Highlights, row => row.Label == "RAM");
        Assert.Equal(new[] { "16 GB", "8 GB" }, ram.Values);
        Assert.Contains("giữ mở", ram.Meaning);
    }

    private sealed class StubChat(string json) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
