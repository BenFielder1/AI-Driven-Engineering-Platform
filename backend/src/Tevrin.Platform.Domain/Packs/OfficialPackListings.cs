namespace Tevrin.Platform.Domain.Packs;

/// <summary>An official pack's marketplace entry: its <c>packs</c> row id (fixed by the M86 migration), id (its slug),
/// title, listing summary and tags.</summary>
public sealed record OfficialPackListing(Guid PackId, string Slug, string Title, string Summary, IReadOnlyList<string> Tags);

/// <summary>
/// FR-484 (1.0.0): the five official packs as the marketplace lists them. At start-up <c>api</c> makes sure each has its
/// <c>packs</c> row (<c>kind = official</c>, slug = its pack id), its scope <c>pack:&lt;id&gt;</c> and a <c>public</c>,
/// <c>listed</c> listing; the sync only adds what is missing, so an admin's unlist stays. They are published by
/// <see cref="Publisher"/> at the product version.
/// </summary>
public static class OfficialPackListings
{
    /// <summary>Who publishes the official packs.</summary>
    public const string Publisher = "Tevrin";

    public static IReadOnlyList<OfficialPackListing> All { get; } =
    [
        new(new Guid("0193c0de-0001-7000-8000-000000000001"), "coach", "Impulse coaching",
            "Plans and adjusts an athlete's training load from their profile and session logs.", ["coaching", "training"]),
        new(new Guid("0193c0de-0001-7000-8000-000000000002"), "careers", "Job applications",
            "Assesses a job posting against a master CV, then drafts a tailored CV and cover letter.", ["careers", "writing"]),
        new(new Guid("0193c0de-0001-7000-8000-000000000003"), "studio", "Content studio",
            "Researches a topic and produces a grounded script and publishing package.", ["content", "writing"]),
        new(new Guid("0193c0de-0001-7000-8000-000000000004"), "forecasting", "Forecasting desk",
            "Forecasts prediction market questions with grounded evidence, then scores calibration.", ["forecasting", "markets"]),
        new(new Guid("0193c0de-0001-7000-8000-000000000005"), "markets", "Market research desk",
            "Researches a stock idea with price history and risk limits, then grades the call later.", ["research", "markets"]),
    ];

    /// <summary>The official pack with slug <paramref name="slug"/> (case-insensitive), or <c>null</c>.</summary>
    public static OfficialPackListing? Find(string? slug) =>
        All.FirstOrDefault(p => string.Equals(p.Slug, slug, StringComparison.OrdinalIgnoreCase));
}
