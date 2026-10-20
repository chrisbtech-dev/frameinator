using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Core.Assets;

/// <summary>Turns an asset's details into the frame's info overlay, keeping only the lines that are switched on.</summary>
public static class AssetDetailsMapper
{
    public static AssetDetails Map(ImmichAssetInfo asset, DisplaySettings display) => new(
        TakenOn: display.ShowDate && asset.TakenAt is { } at ? DateOnly.FromDateTime(at) : null,
        Location: display.ShowLocation ? JoinLocation(asset) : null,
        Description: display.ShowDescription ? Clean(asset.Description) : null);

    /// <summary>"City, State, Country", skipping blanks and repeats (e.g. city-states like "Singapore, Singapore").</summary>
    private static string? JoinLocation(ImmichAssetInfo asset)
    {
        var parts = new[] { asset.City, asset.State, asset.Country }
            .Select(Clean)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
