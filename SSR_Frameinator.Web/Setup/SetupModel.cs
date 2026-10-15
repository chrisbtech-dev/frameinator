using System.ComponentModel.DataAnnotations;

namespace SSR_Frameinator.Web.Setup;

/// <summary>
/// Form model for the setup page's connection step. The address is entered as host + port + an "HTTP" checkbox
/// (HTTPS by default) and combined into <see cref="ServerUrl"/>; a pasted full URL is understood too.
/// </summary>
public sealed class SetupModel : IValidatableObject
{
    public const string DefaultPort = "2283"; // Immich's default

    [Required(ErrorMessage = "Enter your Immich server address.")]
    public string Host { get; set; } = "";

    public string Port { get; set; } = DefaultPort;

    public bool UseHttp { get; set; }

    [Required(ErrorMessage = "Enter an Immich API key.")]
    public string ApiKey { get; set; } = "";

    /// <summary>The combined address, or "" when the host isn't usable (validation reports why).</summary>
    public string ServerUrl => TryBuildUrl(out var url) ? url : "";

    /// <summary>Fills the address fields from a saved URL, e.g. <c>http://192.168.1.50:2283</c>.</summary>
    public void SetFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return;
        }

        UseHttp = uri.Scheme == Uri.UriSchemeHttp;
        Host = uri.Host + uri.AbsolutePath.TrimEnd('/');
        Port = uri.IsDefaultPort ? "" : uri.Port.ToString();
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(Port) && !IsValidPort(Port.Trim()))
        {
            yield return new ValidationResult("The port is a number from 1 to 65535, e.g. 2283.", [nameof(Port)]);
        }
        else if (!string.IsNullOrWhiteSpace(Host) && !TryBuildUrl(out _))
        {
            yield return new ValidationResult(
                "Enter just the server's name or address, e.g. 192.168.1.50 or photos.example.com",
                [nameof(Host)]);
        }
    }

    private bool TryBuildUrl(out string url)
    {
        url = "";
        var host = Host.Trim();
        if (host.Length == 0)
        {
            return false;
        }

        // Someone pasted a whole URL: take its scheme and port instead of making them retype it.
        var scheme = UseHttp ? Uri.UriSchemeHttp : Uri.UriSchemeHttps;
        var port = Port.Trim();
        if (host.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(host, UriKind.Absolute, out var pasted)
                || (pasted.Scheme != Uri.UriSchemeHttp && pasted.Scheme != Uri.UriSchemeHttps))
            {
                return false;
            }

            scheme = pasted.Scheme;
            host = pasted.Host + pasted.AbsolutePath;
            port = pasted.IsDefaultPort ? "" : pasted.Port.ToString(); // a pasted URL without a port means its standard one
        }

        if (port.Length > 0 && !IsValidPort(port))
        {
            return false;
        }

        // Split off an optional path (Immich under a sub-path behind a proxy) so the port goes after the host.
        var slash = host.IndexOf('/');
        var path = slash < 0 ? "" : host[slash..].TrimEnd('/');
        var name = slash < 0 ? host : host[..slash];

        if (name.Length == 0 || Uri.CheckHostName(name.Trim('[', ']')) == UriHostNameType.Unknown)
        {
            return false;
        }

        var builder = new UriBuilder(scheme, name) { Path = path };
        if (port.Length > 0)
        {
            builder.Port = int.Parse(port);
        }

        url = builder.Uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return true;
    }

    private static bool IsValidPort(string port) => int.TryParse(port, out var p) && p is >= 1 and <= 65535;
}
