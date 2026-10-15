namespace SSR_Frameinator.Core.Dto;

/// <summary>The fields we use from Immich's AssetResponseDto (GET /api/assets/{id}).</summary>
public class ImmichAsset
{
    public string Id { get; set; } = "";

    /// <summary>
    /// Wall-clock time where the photo was taken, encoded as if it were UTC (Immich's convention),
    /// so its date part is the local calendar date. Prefer this over exif dateTimeOriginal for display.
    /// </summary>
    public DateTime? LocalDateTime { get; set; }

    public DateTime? FileCreatedAt { get; set; }

    public ImmichExif? ExifInfo { get; set; }
}

public class ImmichExif
{
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Country { get; set; }
    public string? Description { get; set; }
}
