using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Core.Immich;
using SSR_Frameinator.Core.Settings;

namespace SSR_Frameinator.Core.Setup;

/// <summary>Setup settings, bound from the "Setup" section.</summary>
public sealed class SetupOptions
{
    /// <summary>A PIN chosen via configuration (env Setup__Pin). Wins over the generated one; never stored.</summary>
    public string Pin { get; set; } = "";

    /// <summary>The generated PIN as a one-way hash (<see cref="PinHasher"/>), written by <see cref="SettingsStore"/>.</summary>
    public string PinHash { get; set; } = "";

    /// <summary>How v0.3 and earlier stored the generated PIN (encrypted). Converted to <see cref="PinHash"/> at startup.</summary>
    public string PinProtected { get; set; } = "";

    /// <summary>
    /// Allow /setup from outside the local network (env Setup__AllowRemote). Off by default: from a public address
    /// the setup page doesn't exist. Turn it on only with a login in front of /setup at the reverse proxy.
    /// </summary>
    public bool AllowRemote { get; set; }

    public bool IsCustom => !string.IsNullOrWhiteSpace(Pin);
}

public enum PinCheck
{
    Ok,
    Wrong,
    TooManyAttempts,
}

/// <summary>
/// Locks setup with a PIN. The first setup is open (there's nothing to protect yet); the PIN is created when the
/// first connection is saved (or at startup when Immich was configured through the environment), and from then on
/// changing anything needs it, whether or not the saved API key can still be decrypted.
///
/// Wrong guesses are limited per device (by network address): every <see cref="MaxFailures"/> wrong PINs block
/// that device for longer (1, 5, 15, then 60 minutes), so one person guessing can't lock everyone else out.
/// A global cap (<see cref="GlobalMaxFailures"/> wrong PINs in <see cref="GlobalWindow"/>) stops someone who
/// keeps changing address.
/// </summary>
public sealed class SetupPinGuard(
    IOptionsMonitor<SetupOptions> options,
    IOptionsMonitor<ImmichOptions> immich,
    SettingsStore store,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<SetupPinGuard> logger)
{
    public const int MaxFailures = 5;
    public const int GlobalMaxFailures = 50;
    public static readonly TimeSpan GlobalWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan GlobalLockout = TimeSpan.FromMinutes(15);

    /// <summary>How long a device is blocked after its 1st, 2nd, 3rd... round of wrong PINs (the last repeats).</summary>
    public static readonly IReadOnlyList<TimeSpan> Lockouts =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    private sealed class ClientState
    {
        public int Failures;
        public int Lockouts;
        public DateTimeOffset LockedUntil;
        public DateTimeOffset LastSeen;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, ClientState> _clients = new(StringComparer.Ordinal);
    private readonly Queue<DateTimeOffset> _recentFailures = new();
    private DateTimeOffset _globalLockedUntil;
    private (byte[] Attempt, string Against)? _lastVerified; // skips re-hashing the same right PIN on every call

    /// <summary>True when the PIN comes from configuration (Setup__Pin).</summary>
    public bool IsCustom => options.CurrentValue.IsCustom;

    /// <summary>A PIN exists, so setup needs it.</summary>
    public bool IsLocked => IsCustom || options.CurrentValue.PinHash.Length > 0;

    /// <summary>
    /// At startup: converts a PIN saved by v0.3 or earlier (encrypted) to a hash, and creates one if Immich was
    /// configured through the environment (so setup never sits open). A PIN shown in the log here is shown once.
    /// </summary>
    public async Task EnsurePinAsync(CancellationToken cancellationToken = default)
    {
        var current = options.CurrentValue;
        if (IsCustom)
        {
            logger.LogInformation("Setup PIN: set by configuration (Setup__Pin).");
            return;
        }

        if (current.PinHash.Length == 0 && store.UnprotectPin(current.PinProtected) is { Length: > 0 } legacy)
        {
            await SavePinAsync(legacy, cancellationToken);
            logger.LogWarning(
                "Setup PIN: {Pin} (unchanged). From now on it's stored as a one-way hash and no longer printed at " +
                "startup: write it down. If you lose it: dotnet SSR_Frameinator.Web.dll --reset-pin", legacy);
            return;
        }

        if (current.PinHash.Length == 0 && immich.CurrentValue.IsConfigured)
        {
            var pin = await CreatePinAsync(cancellationToken);
            logger.LogWarning(
                "Setup PIN: {Pin}. It's shown only this once: write it down. It's needed to change settings on /setup. " +
                "If you lose it: dotnet SSR_Frameinator.Web.dll --reset-pin", pin);
        }
    }

    /// <summary>Generates a new random 6-digit PIN, saves its hash and returns it (the only time it's readable).</summary>
    public async Task<string> CreatePinAsync(CancellationToken cancellationToken = default)
    {
        var pin = NewPin();
        await SavePinAsync(pin, cancellationToken);
        return pin;
    }

    public static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    /// <summary>Checks a PIN from <paramref name="client"/> (its network address), with per-device and global limits.</summary>
    public PinCheck Check(string? attempt, string client)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            Prune(now);
            var state = _clients.TryGetValue(client, out var existing) ? existing : _clients[client] = new ClientState();
            state.LastSeen = now;

            if (now < state.LockedUntil || now < _globalLockedUntil)
            {
                return PinCheck.TooManyAttempts;
            }

            if (Matches(attempt?.Trim()))
            {
                _clients.Remove(client);
                return PinCheck.Ok;
            }

            _recentFailures.Enqueue(now);
            if (_recentFailures.Count >= GlobalMaxFailures)
            {
                _globalLockedUntil = now + GlobalLockout;
                _recentFailures.Clear();
                logger.LogWarning("{Count} wrong setup PINs in {Minutes} minutes; setup is blocked for everyone for {Lockout} minutes.",
                    GlobalMaxFailures, GlobalWindow.TotalMinutes, GlobalLockout.TotalMinutes);
                return PinCheck.TooManyAttempts;
            }

            if (++state.Failures >= MaxFailures)
            {
                var lockout = Lockouts[Math.Min(state.Lockouts, Lockouts.Count - 1)];
                state.Failures = 0;
                state.Lockouts++;
                state.LockedUntil = now + lockout;
                logger.LogWarning("Too many wrong setup PINs from {Client}; it's blocked for {Minutes} minute(s).", client, lockout.TotalMinutes);
                return PinCheck.TooManyAttempts;
            }

            return PinCheck.Wrong;
        }
    }

    private bool Matches(string? attempt)
    {
        if (string.IsNullOrEmpty(attempt))
        {
            return false;
        }

        var current = options.CurrentValue;
        if (current.IsCustom)
        {
            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(attempt), Encoding.UTF8.GetBytes(current.Pin.Trim()));
        }

        if (current.PinHash.Length == 0)
        {
            return false;
        }

        // The setup page sends the PIN with every change; PBKDF2 is deliberately slow, so remember the last match.
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(attempt));
        if (_lastVerified is { } last && last.Against == current.PinHash && CryptographicOperations.FixedTimeEquals(last.Attempt, digest))
        {
            return true;
        }

        if (!PinHasher.Verify(attempt, current.PinHash))
        {
            return false;
        }

        _lastVerified = (digest, current.PinHash);
        return true;
    }

    /// <summary>Forgets devices that haven't tried for a day and failures outside the global window.</summary>
    private void Prune(DateTimeOffset now)
    {
        while (_recentFailures.Count > 0 && now - _recentFailures.Peek() > GlobalWindow)
        {
            _recentFailures.Dequeue();
        }

        if (_clients.Count > 256)
        {
            foreach (var stale in _clients.Where(c => now - c.Value.LastSeen > TimeSpan.FromDays(1) && now >= c.Value.LockedUntil)
                         .Select(c => c.Key).ToList())
            {
                _clients.Remove(stale);
            }
        }
    }

    private async Task SavePinAsync(string pin, CancellationToken cancellationToken)
    {
        await store.SavePinHashAsync(PinHasher.Hash(pin), cancellationToken);
        (configuration as IConfigurationRoot)?.Reload();
    }
}
