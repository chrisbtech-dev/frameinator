using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using SSR_Frameinator.Api.Immich;
using SSR_Frameinator.Api.Settings;

namespace SSR_Frameinator.Api.Setup;

/// <summary>
/// Setup PIN settings, bound from the "Setup" section. <see cref="Pin"/> can be set by the person running the
/// container (env <c>Setup__Pin</c>); otherwise a generated PIN is stored encrypted as <see cref="PinProtected"/>.
/// </summary>
public sealed class SetupOptions
{
    /// <summary>A PIN chosen via configuration (e.g. env Setup__Pin). Wins over the generated one.</summary>
    public string Pin { get; set; } = "";

    /// <summary>The generated PIN, encrypted with Data Protection (written by <see cref="SettingsStore"/>).</summary>
    public string PinProtected { get; set; } = "";

    /// <summary>The PIN in effect after PostConfigure: <see cref="Pin"/> if set, else the decrypted generated one.</summary>
    public string EffectivePin { get; set; } = "";

    public bool IsCustom { get; set; }
}

public enum PinCheck
{
    Ok,
    Wrong,
    TooManyAttempts,
}

/// <summary>
/// Locks the setup endpoints once Frameinator is configured. The first setup is open (there's nothing to
/// protect yet); after that, changing anything needs the PIN. Wrong guesses are rate-limited.
/// </summary>
public sealed class SetupPinGuard(
    IOptionsMonitor<SetupOptions> options,
    IOptionsMonitor<ImmichOptions> immich,
    SettingsStore store,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<SetupPinGuard> logger)
{
    public const string HeaderName = "X-Setup-Pin";
    public const int MaxFailures = 5;
    public static readonly TimeSpan Lockout = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private int _failures;
    private DateTimeOffset _lockedUntil;

    public string Pin => options.CurrentValue.EffectivePin;

    /// <summary>True when the PIN came from configuration (so it shouldn't be echoed back to the browser).</summary>
    public bool IsCustom => options.CurrentValue.IsCustom;

    /// <summary>Setup needs the PIN: Immich is configured and there is a PIN.</summary>
    public bool IsLocked => immich.CurrentValue.IsConfigured && Pin.Length > 0;

    /// <summary>Makes sure a PIN exists, generating and saving a random 6-digit one if none was configured.</summary>
    public async Task EnsurePinAsync(CancellationToken cancellationToken = default)
    {
        if (Pin.Length > 0)
        {
            return;
        }

        var generated = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        await store.SaveSetupPinAsync(generated, cancellationToken);
        (configuration as IConfigurationRoot)?.Reload();
    }

    /// <summary>Writes the PIN (or where it comes from) to the log, so whoever runs the container can find it.</summary>
    public void LogPin()
    {
        if (IsCustom)
        {
            logger.LogInformation("Setup PIN: set by configuration (Setup__Pin).");
        }
        else
        {
            logger.LogInformation(
                "Setup PIN: {Pin}. It's needed to change settings on /setup once Frameinator is set up. " +
                "Set Setup__Pin to choose your own.", Pin);
        }
    }

    public PinCheck Check(string? attempt)
    {
        lock (_gate)
        {
            if (time.GetUtcNow() < _lockedUntil)
            {
                return PinCheck.TooManyAttempts;
            }

            var expected = Pin;
            if (expected.Length > 0 && attempt is not null && FixedTimeEquals(attempt.Trim(), expected))
            {
                _failures = 0;
                return PinCheck.Ok;
            }

            if (++_failures >= MaxFailures)
            {
                _failures = 0;
                _lockedUntil = time.GetUtcNow() + Lockout;
                logger.LogWarning("Too many wrong setup PINs; setup is blocked for {Minutes} minute(s).", Lockout.TotalMinutes);
                return PinCheck.TooManyAttempts;
            }

            return PinCheck.Wrong;
        }
    }

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

/// <summary>Requires the <see cref="SetupPinGuard.HeaderName"/> header on locked setup endpoints.</summary>
public sealed class SetupPinFilter(SetupPinGuard guard) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!guard.IsLocked)
        {
            return await next(context); // first-time setup: nothing to protect yet
        }

        return guard.Check(context.HttpContext.Request.Headers[SetupPinGuard.HeaderName].ToString()) switch
        {
            PinCheck.Ok => await next(context),
            PinCheck.TooManyAttempts => Results.Problem(
                "Too many wrong PINs. Wait a minute and try again.", statusCode: StatusCodes.Status429TooManyRequests),
            _ => Results.Problem("Setup is locked. Enter the setup PIN.", statusCode: StatusCodes.Status401Unauthorized),
        };
    }
}
