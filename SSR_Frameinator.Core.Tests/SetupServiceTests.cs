using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using SSR_Frameinator.Contracts.Frame;
using SSR_Frameinator.Contracts.Setup;
using SSR_Frameinator.Core.Calendar;
using SSR_Frameinator.Core.Display;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Services;
using SSR_Frameinator.Core.Settings;
using SSR_Frameinator.Core.Setup;
using SSR_Frameinator.Core.Tests.Fakes;

namespace SSR_Frameinator.Core.Tests;

/// <summary>
/// The setup page calls <see cref="SetupService"/> in-process, so this is where the setup PIN is enforced.
/// These check that every protected call is refused without the right PIN once Frameinator is set up.
/// </summary>
public sealed class SetupServiceTests : IDisposable
{
    private const string Pin = "123456";
    private const string Locked = "Setup is locked. Enter the setup PIN.";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "frameinator-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _settingsPath;
    private readonly FakeTimeProvider _time = new();
    private readonly TestOptionsMonitor<ImmichOptions> _immich = new(Configured());
    private readonly SettingsStore _store;
    private readonly FailingHandler _http = new();

    public SetupServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _settingsPath = Path.Combine(_dir, "settings.json");
        _store = new SettingsStore(_settingsPath, new EphemeralDataProtectionProvider());
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Status_says_locked_once_set_up()
    {
        var status = CreateService().GetStatus();

        Assert.True(status.Configured);
        Assert.True(status.Locked);
    }

    [Fact]
    public async Task First_time_setup_needs_no_PIN()
    {
        _immich.CurrentValue = new ImmichOptions(); // not configured yet, and no PIN created yet

        var error = await CreateService(new SetupOptions()).SaveDisplayAsync(null, DisplaySettings.Default);

        Assert.Null(error);
        Assert.True(File.Exists(_settingsPath));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("654321")]
    public async Task Once_set_up_nothing_changes_without_the_right_PIN(string? pin)
    {
        var service = CreateService();

        // Each call is refused. (After five wrong PINs the refusal becomes the lockout message, which is still a refusal.)
        AssertRefused(await service.SaveDisplayAsync(pin, DisplaySettings.Default));
        AssertRefused(await service.SaveAlbumsAsync(pin, []));
        AssertRefused((await service.GetAlbumsAsync(pin)).Error);
        AssertRefused((await service.TestConnectionAsync(pin, new SetupConnectionRequest("http://x:2283", "k"))).Message);
        AssertRefused((await service.SaveConnectionAsync(pin, new SetupConnectionRequest("http://x:2283", "k"))).Message);
        Assert.Null(await service.GetPreviewAsync(pin));
        AssertRefused(service.GetCalendars(pin).Error);
        AssertRefused((await service.TestCalendarAsync(pin, "https://calendar.example/a.ics")).Message);
        AssertRefused((await service.AddCalendarAsync(pin, "Family", "https://calendar.example/a.ics", null)).Message);
        AssertRefused(await service.UpdateCalendarAsync(pin, "id", "x", null));
        AssertRefused(await service.RemoveCalendarAsync(pin, "id"));
        Assert.Empty((await service.GetCalendarEventsAsync(pin)).Occurrences);

        Assert.False(File.Exists(_settingsPath));  // nothing was written
        Assert.Equal(0, _http.Calls);             // and neither Immich nor a calendar was contacted
    }

    [Fact]
    public async Task The_right_PIN_lets_changes_through()
    {
        var error = await CreateService().SaveDisplayAsync(Pin, DisplaySettings.Default with { ShowClock = true });

        Assert.Null(error);
        Assert.Contains("\"ShowClock\": true", await File.ReadAllTextAsync(_settingsPath));
    }

    [Fact]
    public async Task Too_many_wrong_PINs_lock_out_even_the_right_one()
    {
        var service = CreateService();

        for (var i = 0; i < SetupPinGuard.MaxFailures; i++)
        {
            service.Unlock("000000");
        }

        Assert.False(service.Unlock(Pin).Ok);
        Assert.Contains("Too many wrong PINs", await service.SaveDisplayAsync(Pin, DisplaySettings.Default));
    }

    [Fact]
    public void Unlock_reports_right_and_wrong_PINs()
    {
        var service = CreateService();

        Assert.True(service.Unlock(Pin).Ok);
        Assert.False(service.Unlock("nope").Ok);
    }

    private SetupService CreateService(SetupOptions? setup = null)
    {
        var configuration = new ConfigurationBuilder().Build();
        var guard = new SetupPinGuard(
            new TestOptionsMonitor<SetupOptions>(setup ?? new SetupOptions { PinHash = PinHasher.Hash(Pin) }),
            _immich,
            _store,
            configuration,
            _time,
            NullLogger<SetupPinGuard>.Instance);

        return new SetupService(
            _immich,
            new TestOptionsMonitor<DisplayOptions>(new DisplayOptions()),
            guard,
            _store,
            new ImmichProbe(new HttpClient(_http)),
            new PhotoFetchService(new HttpClient(_http) { BaseAddress = new Uri("http://immich.local/") }),
            new PhotoPoolService(() => new FakeAssetSource(), _immich, NullLogger<PhotoPoolService>.Instance, _time),
            new CalendarService(
                new StubHttpClientFactory(_http),
                new TestOptionsMonitor<CalendarOptions>(new CalendarOptions()),
                _time,
                NullLogger<CalendarService>.Instance),
            new HttpContextAccessor(),
            configuration);
    }

    private static void AssertRefused(string? message) =>
        Assert.True(
            message == Locked || message?.StartsWith("Too many wrong PINs", StringComparison.Ordinal) == true,
            $"Expected the call to be refused, but got: {message ?? "(allowed)"}");

    private static ImmichOptions Configured() => new()
    {
        ServerUrl = "http://immich.local:2283",
        ApiKey = "test-key",
    };

    /// <summary>Counts calls and fails them: refused setup calls must never reach Immich.</summary>
    private sealed class FailingHandler : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            throw new HttpRequestException("No network in tests.");
        }
    }
}
