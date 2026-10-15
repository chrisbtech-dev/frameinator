using SSR_Frameinator.Core.Dto;
using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Core.Assets;

/// <summary>Turns an Immich asset into the frame's info overlay, keeping only the lines that are switched on.</summary>
public static class AssetDetailsMapper
{
    public static AssetDetails Map(ImmichAsset asset, DisplaySettings display)
    {
        var takenAt = asset.LocalDateTime ?? asset.FileCreatedAt;

        return new AssetDetails(
            TakenOn: display.ShowDate && takenAt is { } at ? DateOnly.FromDateTime(at) : null,
            Location: display.ShowLocation ? JoinLocation(asset.ExifInfo) : null,
            Description: display.ShowDescription ? Clean(asset.ExifInfo?.Description) : null);
    }

    /// <summary>"City, State, Country", skipping blanks and repeats (e.g. city-states like "Singapore, Singapore").</summary>
    private static string? JoinLocation(ImmichExif? exif)
    {
        if (exif is null)
        {
            return null;
        }

        var parts = new[] { exif.City, exif.State, exif.Country }
            .Select(Clean)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
