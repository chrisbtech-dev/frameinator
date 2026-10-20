namespace SSR_Frameinator.Core.Dto.ImmichDto;

/// <summary>
/// The bits of GET api/assets/{id} the overlay uses. Immich sends a lot more, but anything not listed here just
/// gets skipped when it's read.
/// </summary>
public class ImmichGetAssetInfoResponse
{
    public ExifResponseDto? ExifInfo { get; set; }

    // Wall-clock time where the photo was taken, which is the date people expect to see.
    public DateTime? LocalDateTime { get; set; }

    // Fallback for assets that don't have a localDateTime.
    public DateTime? FileCreatedAt { get; set; }
}

public class ExifResponseDto
{
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Country { get; set; }
    public string? Description { get; set; }
}
