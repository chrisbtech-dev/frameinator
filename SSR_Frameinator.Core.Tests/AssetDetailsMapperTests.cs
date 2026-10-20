using SSR_Frameinator.Core.Assets;
using SSR_Frameinator.Core.Immich;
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
    public void Location_skips_blanks_and_repeats()
    {
        var asset = new ImmichAssetInfo(null, "Singapore", " ", "Singapore", null);

        Assert.Equal("Singapore", AssetDetailsMapper.Map(asset, Everything).Location);
    }

    [Fact]
    public void An_asset_without_metadata_maps_to_empty_details()
    {
        var details = AssetDetailsMapper.Map(new ImmichAssetInfo(null, null, null, null, null), Everything);

        Assert.True(details.IsEmpty);
    }

    private static ImmichAssetInfo FullAsset() => new(
        TakenAt: new DateTime(2025, 7, 14, 19, 45, 0),
        City: "Asheville",
        State: "North Carolina",
        Country: "United States",
        Description: "  Sunset from the overlook  ");
}
