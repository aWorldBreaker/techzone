namespace TechZone.Models;

public sealed record NeedPriceStep(CompareColumn? WithinBudget, CompareColumn? Next,
    IReadOnlyList<CompareHighlight> Differences);

public sealed record NeedBundle(CompareColumn? Main, CompareColumn? Accessory,
    IReadOnlyList<CompareColumn> MainChoices, IReadOnlyList<CompareColumn> AccessoryChoices,
    decimal? Shortfall = null, string? Notice = null);
