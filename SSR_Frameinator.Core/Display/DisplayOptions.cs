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
    public bool ShowCalendar { get; set; } = DisplaySettings.Default.ShowCalendar;
    public FrameCorner CalendarCorner { get; set; } = DisplaySettings.Default.CalendarCorner;
    public int CalendarDays { get; set; } = DisplaySettings.DefaultCalendarDays;
    public int CalendarMaxEvents { get; set; } = DisplaySettings.DefaultCalendarMaxEvents;
    public int CalendarTextSize { get; set; } = DisplaySettings.DefaultTextSize;
    public bool CalendarShowTime { get; set; } = DisplaySettings.Default.CalendarShowTime;
    public bool CalendarShowEndTime { get; set; } = DisplaySettings.Default.CalendarShowEndTime;
    public bool CalendarShowLocation { get; set; } = DisplaySettings.Default.CalendarShowLocation;
    public bool CalendarShowName { get; set; } = DisplaySettings.Default.CalendarShowName;
    public bool CalendarShowColor { get; set; } = DisplaySettings.Default.CalendarShowColor;
    public bool CalendarShowAllDay { get; set; } = DisplaySettings.Default.CalendarShowAllDay;
    public bool CalendarRotate { get; set; } = DisplaySettings.Default.CalendarRotate;
    public int CalendarRotateSeconds { get; set; } = DisplaySettings.DefaultCalendarRotateSeconds;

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
        ClockDateSize,
        ShowCalendar,
        Enum.IsDefined(CalendarCorner) ? CalendarCorner : DisplaySettings.Default.CalendarCorner,
        CalendarDays,
        CalendarMaxEvents,
        CalendarTextSize,
        CalendarShowTime,
        CalendarShowEndTime,
        CalendarShowLocation,
        CalendarShowName,
        CalendarShowColor,
        CalendarShowAllDay,
        CalendarRotate,
        CalendarRotateSeconds).Normalized();
}
