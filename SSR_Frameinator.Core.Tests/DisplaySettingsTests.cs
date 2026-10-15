using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SSR_Frameinator.Core.Display;
using SSR_Frameinator.Contracts.Frame;

namespace SSR_Frameinator.Core.Tests;

public class DisplaySettingsTests
{
    [Fact]
    public void Json_from_older_versions_still_loads_with_defaults_and_ignores_the_removed_people_option()
    {
        const string json = """
            {"showDate":true,"showLocation":false,"showDescription":false,"showPeople":true,"motionEffect":true,"intervalSeconds":20}
            """;

        var settings = JsonSerializer.Deserialize<DisplaySettings>(json, JsonSerializerOptions.Web)!;

        Assert.Equal(20, settings.IntervalSeconds);
        Assert.False(settings.ShowClock);
        Assert.True(settings.BlurBackground);
        Assert.Equal(FrameCorner.BottomRight, settings.InfoCorner);
        Assert.Equal(FrameCorner.BottomLeft, settings.ClockCorner);
        Assert.Equal(FrameCorner.TopRight, settings.CalendarCorner);
        Assert.True(settings.CalendarRotate);
        Assert.Equal(DisplaySettings.DefaultCalendarRotateSeconds, settings.CalendarRotateSeconds);
        Assert.Equal(100, settings.InfoTextSize);
        Assert.Equal(100, settings.ClockTimeSize);
        Assert.Equal(100, settings.ClockDateSize);
    }

    [Fact]
    public void A_saved_settings_file_with_the_old_ShowPeople_key_still_binds()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Display:ShowPeople"] = "true",
                ["Display:ShowDate"] = "false",
            })
            .Build();

        var options = new DisplayOptions();
        configuration.GetSection("Display").Bind(options);

        Assert.False(options.ToSettings().ShowDate);
    }

    [Theory]
    [InlineData(0, 100)]     // missing / zero means default
    [InlineData(-20, 100)]
    [InlineData(10, 50)]     // below the minimum
    [InlineData(130, 130)]
    [InlineData(1000, 250)]  // above the maximum
    public void Text_sizes_are_kept_in_range(int saved, int expected)
    {
        var settings = (DisplaySettings.Default with
        {
            InfoTextSize = saved,
            ClockTimeSize = saved,
            ClockDateSize = saved,
        }).Normalized();

        Assert.Equal(expected, settings.InfoTextSize);
        Assert.Equal(expected, settings.ClockTimeSize);
        Assert.Equal(expected, settings.ClockDateSize);
    }

    [Fact]
    public void Corners_travel_as_readable_names()
    {
        var json = JsonSerializer.Serialize(
            DisplaySettings.Default with { InfoCorner = FrameCorner.TopLeft },
            JsonSerializerOptions.Web);

        Assert.Contains("\"infoCorner\":\"TopLeft\"", json);
    }

    [Fact]
    public void Options_bind_from_saved_settings_json()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Display:ShowClock"] = "true",
                ["Display:ClockCorner"] = "TopLeft",
                ["Display:BlurBackground"] = "false",
            })
            .Build();

        var options = new DisplayOptions();
        configuration.GetSection("Display").Bind(options);
        var settings = options.ToSettings();

        Assert.True(settings.ShowClock);
        Assert.Equal(FrameCorner.TopLeft, settings.ClockCorner);
        Assert.False(settings.BlurBackground);
        Assert.Equal(FrameCorner.BottomRight, settings.InfoCorner); // untouched values keep their defaults
    }

    [Fact]
    public void Changing_any_new_option_changes_the_version_so_frames_reload()
    {
        var baseline = DisplaySettings.Default;

        Assert.NotEqual(baseline.ToVersion(), (baseline with { ShowClock = true }).ToVersion());
        Assert.NotEqual(baseline.ToVersion(), (baseline with { BlurBackground = false }).ToVersion());
        Assert.NotEqual(baseline.ToVersion(), (baseline with { InfoCorner = FrameCorner.TopLeft }).ToVersion());
        Assert.NotEqual(baseline.ToVersion(), (baseline with { ClockCorner = FrameCorner.TopLeft }).ToVersion());
        Assert.NotEqual(baseline.ToVersion(), (baseline with { CalendarRotate = false }).ToVersion());
        Assert.NotEqual(baseline.ToVersion(), (baseline with { CalendarRotateSeconds = 30 }).ToVersion());
        Assert.NotEqual(baseline.ToVersion(), (baseline with { InfoTextSize = 120 }).ToVersion());
        Assert.NotEqual(baseline.ToVersion(), (baseline with { ClockTimeSize = 120 }).ToVersion());
        Assert.NotEqual(baseline.ToVersion(), (baseline with { ClockDateSize = 120 }).ToVersion());
    }
}
