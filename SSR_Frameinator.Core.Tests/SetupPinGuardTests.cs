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
    private const string Me = "192.168.1.20";
    private const string Them = "192.168.1.66";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "frameinator-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _settingsPath;
    private readonly FakeTimeProvider _time = new();
    private readonly TestOptionsMonitor<SetupOptions> _setup = new(new SetupOptions { PinHash = PinHasher.Hash(Pin) });
    private readonly TestOptionsMonitor<ImmichOptions> _immich = new(new ImmichOptions
    {
        ServerUrl = "http://immich.local:2283",
        ApiKey = "test-key",
    });
    private readonly IDataProtectionProvider _dataProtection = new EphemeralDataProtectionProvider();
    private readonly SettingsStore _store;

    public SetupPinGuardTests()
    {
        Directory.CreateDirectory(_dir);
        _settingsPath = Path.Combine(_dir, "settings.json");
        _store = new SettingsStore(_settingsPath, _dataProtection);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Without_a_PIN_setup_is_open()
    {
        _setup.CurrentValue = new SetupOptions();

        var guard = CreateGuard();

        Assert.False(guard.IsLocked);
        Assert.Equal(PinCheck.Wrong, guard.Check("", Me));
    }

    [Fact]
    public void A_PIN_locks_setup_even_when_the_saved_API_key_cant_be_decrypted()
    {
        _immich.CurrentValue = new ImmichOptions(); // e.g. data/keys was lost: Immich looks unconfigured

        Assert.True(CreateGuard().IsLocked);
    }

    [Fact]
    public void A_configured_PIN_locks_setup_from_the_start()
    {
        _setup.CurrentValue = new SetupOptions { Pin = "4242" };
        _immich.CurrentValue = new ImmichOptions();

        var guard = CreateGuard();

        Assert.True(guard.IsLocked);
        Assert.Equal(PinCheck.Ok, guard.Check("4242", Me));
    }

    [Fact]
    public void The_right_PIN_is_accepted_and_a_wrong_one_is_not()
    {
        var guard = CreateGuard();

        Assert.Equal(PinCheck.Ok, guard.Check(Pin, Me));
        Assert.Equal(PinCheck.Ok, guard.Check($"  {Pin} ", Me)); // pasted with spaces
        Assert.Equal(PinCheck.Wrong, guard.Check("654321", Me));
        Assert.Equal(PinCheck.Wrong, guard.Check("", Me));
        Assert.Equal(PinCheck.Wrong, guard.Check(null, Me));
    }

    [Fact]
    public void Wrong_guesses_block_only_the_device_making_them()
    {
        var guard = CreateGuard();

        GuessWrong(guard, Them, SetupPinGuard.MaxFailures);

        Assert.Equal(PinCheck.TooManyAttempts, guard.Check(Pin, Them)); // even the right PIN, from them
        Assert.Equal(PinCheck.Ok, guard.Check(Pin, Me));                 // but I'm not affected
    }

    [Fact]
    public void Each_round_of_wrong_guesses_blocks_for_longer()
    {
        var guard = CreateGuard();

        GuessWrong(guard, Them, SetupPinGuard.MaxFailures);
        _time.Advance(SetupPinGuard.Lockouts[0]);
        Assert.Equal(PinCheck.Wrong, guard.Check("000000", Them)); // the first block is over

        GuessWrong(guard, Them, SetupPinGuard.MaxFailures - 1);    // second round
        _time.Advance(SetupPinGuard.Lockouts[0]);
        Assert.Equal(PinCheck.TooManyAttempts, guard.Check(Pin, Them)); // still blocked: this one is longer

        _time.Advance(SetupPinGuard.Lockouts[1] - SetupPinGuard.Lockouts[0]);
        Assert.Equal(PinCheck.Ok, guard.Check(Pin, Them));
    }

    [Fact]
    public void A_right_PIN_resets_the_count()
    {
        var guard = CreateGuard();

        GuessWrong(guard, Me, SetupPinGuard.MaxFailures - 1);
        Assert.Equal(PinCheck.Ok, guard.Check(Pin, Me));
        Assert.Equal(PinCheck.Wrong, guard.Check("000000", Me)); // counting starts again
    }

    [Fact]
    public void Lots_of_wrong_guesses_from_many_addresses_block_everyone_for_a_while()
    {
        var guard = CreateGuard();

        for (var i = 0; i < SetupPinGuard.GlobalMaxFailures; i++)
        {
            guard.Check("000000", $"10.0.0.{i}"); // someone changing address to dodge the per-device limit
        }

        Assert.Equal(PinCheck.TooManyAttempts, guard.Check(Pin, Me));

        _time.Advance(SetupPinGuard.GlobalLockout);
        Assert.Equal(PinCheck.Ok, guard.Check(Pin, Me));
    }

    [Fact]
    public async Task CreatePin_saves_only_a_hash_of_a_six_digit_PIN()
    {
        _setup.CurrentValue = new SetupOptions();

        var pin = await CreateGuard().CreatePinAsync();

        Assert.Matches("^[0-9]{6}$", pin);
        var setup = JsonNode.Parse(await File.ReadAllTextAsync(_settingsPath))!["Setup"]!;
        var hash = setup["PinHash"]!.GetValue<string>();
        Assert.DoesNotContain(pin, hash);
        Assert.True(PinHasher.Verify(pin, hash));
        Assert.Null(setup["PinProtected"]);
    }

    [Fact]
    public async Task An_encrypted_PIN_from_an_older_version_becomes_a_hash_and_keeps_working()
    {
        var legacy = _dataProtection.CreateProtector("SSR_Frameinator.Setup.Pin.v1").Protect(Pin);
        _setup.CurrentValue = new SetupOptions { PinProtected = legacy };

        await CreateGuard().EnsurePinAsync();

        var setup = JsonNode.Parse(await File.ReadAllTextAsync(_settingsPath))!["Setup"]!;
        Assert.Null(setup["PinProtected"]);
        Assert.True(PinHasher.Verify(Pin, setup["PinHash"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Immich_configured_through_the_environment_gets_a_PIN_at_startup()
    {
        _setup.CurrentValue = new SetupOptions();

        await CreateGuard().EnsurePinAsync();

        Assert.NotNull(JsonNode.Parse(await File.ReadAllTextAsync(_settingsPath))!["Setup"]!["PinHash"]);
    }

    [Fact]
    public async Task Startup_leaves_an_existing_PIN_alone()
    {
        await CreateGuard().EnsurePinAsync();

        Assert.False(File.Exists(_settingsPath));
    }

    [Fact]
    public void Hashes_are_salted_and_reject_other_PINs()
    {
        var first = PinHasher.Hash(Pin);

        Assert.NotEqual(first, PinHasher.Hash(Pin));
        Assert.False(PinHasher.Verify("123457", first));
        Assert.False(PinHasher.Verify(Pin, "not-a-hash"));
    }

    private static void GuessWrong(SetupPinGuard guard, string client, int times)
    {
        for (var i = 0; i < times; i++)
        {
            guard.Check("000000", client);
        }
    }

    private SetupPinGuard CreateGuard() => new(
        _setup,
        _immich,
        _store,
        new ConfigurationBuilder().Build(),
        _time,
        NullLogger<SetupPinGuard>.Instance);
}
