using SSR_Frameinator.Core.Assets;
using SSR_Frameinator.Core.Dto;
using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Core.Tests;

public class AssetDetailsMapperTests
{
    private static readonly DisplaySettings Everything =
        DisplaySettings.Default with { ShowDate = true, ShowLocation = true, ShowDescription = true };

    [Fact]
    public void Maps_every_field_when_everything_is_switched_on()
    {
        var details = AssetDetailsMapper.Map(FullAsset(), Everything);

        Assert.Equal(new DateOnly(2025, 7, 14), details.TakenOn);
        Assert.Equal("Asheville, North Carolina, United States", details.Location);
        Assert.Equal("Sunset from the overlook", details.Description);
    }

    [Fact]
    public void Leaves_out_fields_that_are_switched_off()
    {
        var display = Everything with { ShowLocation = false };

        var details = AssetDetailsMapper.Map(FullAsset(), display);

        Assert.NotNull(details.TakenOn);
        Assert.Null(details.Location);
        Assert.NotNull(details.Description);
    }

    [Fact]
    public void Uses_the_local_date_even_when_the_utc_date_would_differ()
    {
        // Immich encodes local wall-clock time as if it were UTC: 23:30 on the 14th stays the 14th.
        var asset = new ImmichAsset { LocalDateTime = new DateTime(2025, 7, 14, 23, 30, 0, DateTimeKind.Utc) };

        Assert.Equal(new DateOnly(2025, 7, 14), AssetDetailsMapper.Map(asset, Everything).TakenOn);
    }

    [Fact]
    public void Falls_back_to_the_file_date_when_there_is_no_local_date()
    {
        var asset = new ImmichAsset { FileCreatedAt = new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc) };

        Assert.Equal(new DateOnly(2024, 1, 2), AssetDetailsMapper.Map(asset, Everything).TakenOn);
    }

    [Fact]
    public void Location_skips_blanks_and_repeats()
    {
        var asset = new ImmichAsset { ExifInfo = new ImmichExif { City = "Singapore", State = " ", Country = "Singapore" } };

        Assert.Equal("Singapore", AssetDetailsMapper.Map(asset, Everything).Location);
    }

    [Fact]
    public void An_asset_without_metadata_maps_to_empty_details()
    {
        var details = AssetDetailsMapper.Map(new ImmichAsset(), Everything);

        Assert.True(details.IsEmpty);
    }

    private static ImmichAsset FullAsset() => new()
    {
        Id = "aaaaaaaa-0000-4000-8000-000000000001",
        LocalDateTime = new DateTime(2025, 7, 14, 19, 45, 0, DateTimeKind.Utc),
        ExifInfo = new ImmichExif
        {
            City = "Asheville",
            State = "North Carolina",
            Country = "United States",
            Description = "  Sunset from the overlook  ",
        },
    };
}
