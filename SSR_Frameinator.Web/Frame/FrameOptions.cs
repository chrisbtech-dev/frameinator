namespace SSR_Frameinator.Web.Frame;

/// <summary>Frame display settings, bound from the "Frame" config section. All optional.</summary>
public sealed class FrameOptions
{
    public const int DefaultIntervalSeconds = 30;
    public const int MinIntervalSeconds = 5;

    public int IntervalSeconds { get; set; } = DefaultIntervalSeconds;
}
