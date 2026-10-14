using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Web.Setup;

/// <summary>Editable copy of <see cref="DisplaySettings"/> for the setup page's Display step.</summary>
public sealed class DisplayModel
{
    public bool ShowDate { get; set; }
    public bool ShowLocation { get; set; }
    public bool ShowDescription { get; set; }
    public bool MotionEffect { get; set; }
    public int IntervalSeconds { get; set; }
    public bool ShowClock { get; set; }
    public bool BlurBackground { get; set; }
    public FrameCorner InfoCorner { get; set; }
    public FrameCorner ClockCorner { get; set; }
    public int InfoTextSize { get; set; }
    public int ClockTimeSize { get; set; }
    public int ClockDateSize { get; set; }

    public static DisplayModel From(DisplaySettings settings) => new()
    {
        ShowDate = settings.ShowDate,
        ShowLocation = settings.ShowLocation,
        ShowDescription = settings.ShowDescription,
        MotionEffect = settings.MotionEffect,
        IntervalSeconds = settings.IntervalSeconds,
        ShowClock = settings.ShowClock,
        BlurBackground = settings.BlurBackground,
        InfoCorner = settings.InfoCorner,
        ClockCorner = settings.ClockCorner,
        InfoTextSize = settings.InfoTextSize,
        ClockTimeSize = settings.ClockTimeSize,
        ClockDateSize = settings.ClockDateSize,
    };

    public DisplaySettings ToSettings() => new DisplaySettings(
        ShowDate,
        ShowLocation,
        ShowDescription,
        MotionEffect,
        IntervalSeconds,
        ShowClock,
        BlurBackground,
        InfoCorner,
        ClockCorner,
        InfoTextSize,
        ClockTimeSize,
        ClockDateSize).Normalized();

    /// <summary>Labels for the corner pickers.</summary>
    public static IReadOnlyList<(FrameCorner Corner, string Label)> CornerOptions { get; } =
    [
        (FrameCorner.TopLeft, "Top left"),
        (FrameCorner.TopRight, "Top right"),
        (FrameCorner.BottomLeft, "Bottom left"),
        (FrameCorner.BottomRight, "Bottom right"),
    ];

    /// <summary>Applies the (unsaved) toggles to a photo's full details, exactly as the frame would.</summary>
    public AssetDetails Filter(AssetDetails all) => new(
        ShowDate ? all.TakenOn : null,
        ShowLocation ? all.Location : null,
        ShowDescription ? all.Description : null);
}

/// <summary>What the preview shows before any real photo is available (or if Immich can't be reached).</summary>
public static class SamplePreview
{
    public const string ImagePath = "preview-sample.svg";

    public static AssetDetails Details { get; } = new(
        new DateOnly(2025, 7, 14),
        "Asheville, North Carolina, United States",
        "Sunset from the overlook");
}
