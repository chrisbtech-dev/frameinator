using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Settings;
using SSR_Frameinator.Core.Setup;
using SSR_Frameinator.Core.Tests.Fakes;

namespace SSR_Frameinator.Core.Tests;

public sealed class SetupPinGuardTests : IDisposable
{
    private const string Pin = "123456";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "frameinator-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new();
    private readonly TestOptionsMonitor<SetupOptions> _setup = new(new SetupOptions { EffectivePin = Pin });
    private readonly TestOptionsMonitor<ImmichOptions> _immich = new(new ImmichOptions
    {
        ServerUrl = "http://immich.local:2283",
        ApiKey = "test-key",
    });
    private readonly SettingsStore _store;

    public SetupPinGuardTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"), new EphemeralDataProtectionProvider());
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void First_time_setup_is_open()
    {
        _immich.CurrentValue = new ImmichOptions(); // not configured yet

        Assert.False(CreateGuard().IsLocked);
    }

    [Fact]
    public void Setup_is_locked_once_Immich_is_configured()
    {
        Assert.True(CreateGuard().IsLocked);
    }

    [Fact]
    public void The_right_PIN_is_accepted_and_a_wrong_one_is_not()
    {
        var guard = CreateGuard();

        Assert.Equal(PinCheck.Ok, guard.Check(Pin));
        Assert.Equal(PinCheck.Ok, guard.Check($"  {Pin} ")); // pasted with spaces
        Assert.Equal(PinCheck.Wrong, guard.Check("654321"));
        Assert.Equal(PinCheck.Wrong, guard.Check(""));
        Assert.Equal(PinCheck.Wrong, guard.Check(null));
    }

    [Fact]
    public void Too_many_wrong_guesses_block_even_the_right_PIN_for_a_while()
    {
        var guard = CreateGuard();

        for (var i = 1; i < SetupPinGuard.MaxFailures; i++)
        {
            Assert.Equal(PinCheck.Wrong, guard.Check("000000"));
        }

        Assert.Equal(PinCheck.TooManyAttempts, guard.Check("000000"));
        Assert.Equal(PinCheck.TooManyAttempts, guard.Check(Pin));

        _time.Advance(SetupPinGuard.Lockout);

        Assert.Equal(PinCheck.Ok, guard.Check(Pin));
    }

    [Fact]
    public void A_right_PIN_resets_the_wrong_guess_count()
    {
        var guard = CreateGuard();

        for (var i = 1; i < SetupPinGuard.MaxFailures; i++)
        {
            guard.Check("000000");
        }

        Assert.Equal(PinCheck.Ok, guard.Check(Pin));
        Assert.Equal(PinCheck.Wrong, guard.Check("000000")); // counting starts again
    }

    [Fact]
    public void Without_any_PIN_nothing_unlocks()
    {
        _setup.CurrentValue = new SetupOptions(); // no PIN at all

        var guard = CreateGuard();

        Assert.False(guard.IsLocked);
        Assert.Equal(PinCheck.Wrong, guard.Check(""));
    }

    [Fact]
    public async Task EnsurePin_generates_and_saves_an_encrypted_six_digit_PIN()
    {
        _setup.CurrentValue = new SetupOptions(); // no PIN yet

        await CreateGuard().EnsurePinAsync();

        var saved = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(_dir, "settings.json")))!;
        var protectedPin = saved["Setup"]!["PinProtected"]!.GetValue<string>();
        var pin = _store.UnprotectPin(protectedPin);

        Assert.NotNull(pin);
        Assert.Matches("^[0-9]{6}$", pin);
        Assert.DoesNotContain(pin!, protectedPin); // stored encrypted, not in plain text
    }

    [Fact]
    public async Task EnsurePin_leaves_an_existing_PIN_alone()
    {
        await CreateGuard().EnsurePinAsync();

        Assert.False(File.Exists(Path.Combine(_dir, "settings.json")));
    }

    private SetupPinGuard CreateGuard() => new(
        _setup,
        _immich,
        _store,
        new ConfigurationBuilder().Build(),
        _time,
        NullLogger<SetupPinGuard>.Instance);
}
