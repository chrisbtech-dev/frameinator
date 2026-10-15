using Microsoft.Extensions.Options;

namespace SSR_Frameinator.Core.Immich;

/// <summary>Thrown when an Immich call is made before a server URL and key are available.</summary>
public sealed class ImmichNotConfiguredException() : InvalidOperationException("Immich isn't set up yet.");

/// <summary>
/// Points the saved-settings Immich client at the current server and adds the API key, reading
/// <see cref="IOptionsMonitor{TOptions}"/> on every request so setup-page changes apply without a restart.
/// Clients using this handler set <see cref="PlaceholderBase"/> as their BaseAddress and call relative
/// paths like "api/albums"; the handler swaps the placeholder host for the real server.
/// </summary>
public sealed class ImmichAuthHandler(IOptionsMonitor<ImmichOptions> options) : DelegatingHandler
{
    public static readonly Uri PlaceholderBase = new("http://immich.invalid/");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var current = options.CurrentValue;
        if (!current.IsConfigured)
        {
            throw new ImmichNotConfiguredException();
        }

        // Only rewrite once: the resilience handler may send the same message again on retry.
        if (request.RequestUri is { } uri && uri.Host == PlaceholderBase.Host)
        {
            request.RequestUri = new Uri(current.BaseUri, uri.PathAndQuery.TrimStart('/'));
        }

        request.Headers.Remove("x-api-key");
        request.Headers.Add("x-api-key", current.ApiKey);

        return base.SendAsync(request, cancellationToken);
    }
}
