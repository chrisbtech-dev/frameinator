using System.Text.Json.Serialization;

namespace SSR_Frameinator.Contracts.Frame;

/// <summary>Where an overlay item (photo info, clock, later the calendar) sits on the frame.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FrameCorner>))]
public enum FrameCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>
/// How the frame looks and behaves. Set on the setup page's Display step; sent to the frame with every photo
/// so tablets pick up changes without anyone touching them. Parameters after IntervalSeconds have defaults so
/// settings saved by older versions (and JSON missing them) still load; old keys that no longer exist
/// (e.g. ShowPeople) are simply ignored.
/// </summary>
/// <param name="InfoTextSize">Photo info text size, percent of normal (date taken, location, description scale together).</param>
/// <param name="ClockTimeSize">Clock time size, percent of normal.</param>
/// <param name="ClockDateSize">Clock date size, percent of normal.</param>
public sealed record DisplaySettings(
    bool ShowDate,
    bool ShowLocation,
    bool ShowDescription,
    bool MotionEffect,
    int IntervalSeconds,
    bool ShowClock = false,
    bool BlurBackground = true,
    FrameCorner InfoCorner = FrameCorner.BottomLeft,
    FrameCorner ClockCorner = FrameCorner.TopRight,
    int InfoTextSize = DisplaySettings.DefaultTextSize,
    int ClockTimeSize = DisplaySettings.DefaultTextSize,
    int ClockDateSize = DisplaySettings.DefaultTextSize)
{
    public const int DefaultIntervalSeconds = 30;
    public const int MinIntervalSeconds = 5;
    public const int MaxIntervalSeconds = 3600;

    public const int DefaultTextSize = 100;
    public const int MinTextSize = 50;
    public const int MaxTextSize = 250;

    public static DisplaySettings Default { get; } = new(
        ShowDate: true,
        ShowLocation: true,
        ShowDescription: false,
        MotionEffect: true,
        IntervalSeconds: DefaultIntervalSeconds);

    /// <summary>True when any info line is switched on (so per-photo details are worth fetching).</summary>
    [JsonIgnore]
    public bool WantsDetails => ShowDate || ShowLocation || ShowDescription;

    /// <summary>Short fingerprint of these settings; the frame reloads itself when it changes.</summary>
    public string ToVersion() =>
        $"{(ShowDate ? 1 : 0)}{(ShowLocation ? 1 : 0)}{(ShowDescription ? 1 : 0)}"
        + $"{(MotionEffect ? 1 : 0)}{(ShowClock ? 1 : 0)}{(BlurBackground ? 1 : 0)}"
        + $"-{(int)InfoCorner}{(int)ClockCorner}-{IntervalSeconds}"
        + $"-{InfoTextSize}.{ClockTimeSize}.{ClockDateSize}";

    /// <summary>Brings an interval into range; zero/negative means "use the default".</summary>
    public static int ClampInterval(int seconds) =>
        seconds <= 0 ? DefaultIntervalSeconds : Math.Clamp(seconds, MinIntervalSeconds, MaxIntervalSeconds);

    /// <summary>Brings a text size (percent) into range; zero/negative means "use the default".</summary>
    public static int ClampTextSize(int percent) =>
        percent <= 0 ? DefaultTextSize : Math.Clamp(percent, MinTextSize, MaxTextSize);

    /// <summary>The same settings with every number brought into range.</summary>
    public DisplaySettings Normalized() => this with
    {
        IntervalSeconds = ClampInterval(IntervalSeconds),
        InfoTextSize = ClampTextSize(InfoTextSize),
        ClockTimeSize = ClampTextSize(ClockTimeSize),
        ClockDateSize = ClampTextSize(ClockDateSize),
    };
}

/// <summary>Per-photo details for the info overlay. Fields that are switched off (or unknown) are null.</summary>
/// <param name="TakenOn">Local calendar date the photo was taken.</param>
/// <param name="Location">e.g. "Asheville, North Carolina, United States of America".</param>
/// <param name="Description">The photo's description/caption in Immich.</param>
public sealed record AssetDetails(
    DateOnly? TakenOn,
    string? Location,
    string? Description)
{
    [JsonIgnore]
    public bool IsEmpty => TakenOn is null && Location is null && Description is null;
}

/// <summary>GET /assets/next on the Api: the photo to show next, its details, and the current display settings.</summary>
public sealed record NextAssetResponse(string Id, AssetDetails? Details, DisplaySettings Display);

/// <summary>
/// GET /setup/preview on the Api: a real photo for the setup page's preview, with <em>all</em> its details
/// (the page applies the unsaved toggles itself). 204 when there's no photo to use; the page then shows a sample.
/// </summary>
public sealed record DisplayPreviewResponse(string AssetId, AssetDetails Details);
