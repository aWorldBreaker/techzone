using System.Text.Json;
using Microsoft.AspNetCore.Session;

namespace TechZone.Services;

public readonly record struct ComparePick(int ProductId, int? VariantId = null);

public static class CompareSelection
{
    private const string SessionKey = "TechZone.Compare";
    public const int Limit = 3;
    private static readonly SemaphoreSlim[] Gates =
        Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1)).ToArray();

    public static List<ComparePick> Read(ISession session)
    {
        var json = session.GetString(SessionKey);
        if (string.IsNullOrEmpty(json)) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
            return document.RootElement.EnumerateArray()
                .Select(item => item.ValueKind switch
                {
                    JsonValueKind.Number when item.TryGetInt32(out var id) => new ComparePick(id),
                    JsonValueKind.Object => item.Deserialize<ComparePick>(),
                    _ => default
                })
                .Where(item => item.ProductId > 0)
                .DistinctBy(item => item.ProductId)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static async Task UpdateAsync(HttpContext context, Func<List<ComparePick>, Task> update)
    {
        // ASP.NET session writes replace a snapshot. Serialize comparison posts sharing the same cookie.
        var cookie = context.Request.Cookies[SessionDefaults.CookieName] ?? string.Empty;
        var gate = Gates[(StringComparer.Ordinal.GetHashCode(cookie) & int.MaxValue) % Gates.Length];
        await gate.WaitAsync(context.RequestAborted);
        try
        {
            var session = context.Session;
            await session.LoadAsync(context.RequestAborted);
            var picks = Read(session);
            var before = picks.ToArray();
            await update(picks);
            if (picks.SequenceEqual(before)) return;
            if (picks.Count == 0) session.Remove(SessionKey);
            else session.SetString(SessionKey, JsonSerializer.Serialize(picks));
            await session.CommitAsync();
        }
        finally
        {
            gate.Release();
        }
    }
}
