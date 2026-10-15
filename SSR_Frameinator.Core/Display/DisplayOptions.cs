using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Core.Display;

/// <summary>
/// Display settings, bound from the "Display" section (written by the setup page's Display step).
/// Every property has a default, so a missing section (or a missing/unknown value) just means "defaults".
/// </summary>
public sealed class DisplayOptions
{
    public bool ShowDate { get; set; } = DisplaySettings.Default.ShowDate;
    public bool ShowLocation { get; set; } = DisplaySettings.Default.ShowLocation;
    public bool ShowDescription { get; set; } = DisplaySettings.Default.ShowDescription;
    public bool MotionEffect { get; set; } = DisplaySettings.Default.MotionEffect;
    public int IntervalSeconds { get; set; } = DisplaySettings.DefaultIntervalSeconds;
    public bool ShowClock { get; set; } = DisplaySettings.Default.ShowClock;
    public bool BlurBackground { get; set; } = DisplaySettings.Default.BlurBackground;
    public FrameCorner InfoCorner { get; set; } = DisplaySettings.Default.InfoCorner;
    public FrameCorner ClockCorner { get; set; } = DisplaySettings.Default.ClockCorner;
    public int InfoTextSize { get; set; } = DisplaySettings.DefaultTextSize;
    public int ClockTimeSize { get; set; } = DisplaySettings.DefaultTextSize;
    public int ClockDateSize { get; set; } = DisplaySettings.DefaultTextSize;

    public DisplaySettings ToSettings() => new DisplaySettings(
        ShowDate,
        ShowLocation,
        ShowDescription,
        MotionEffect,
        IntervalSeconds,
        ShowClock,
        BlurBackground,
        Enum.IsDefined(InfoCorner) ? InfoCorner : DisplaySettings.Default.InfoCorner,
        Enum.IsDefined(ClockCorner) ? ClockCorner : DisplaySettings.Default.ClockCorner,
        InfoTextSize,
        ClockTimeSize,
        ClockDateSize).Normalized();
}
