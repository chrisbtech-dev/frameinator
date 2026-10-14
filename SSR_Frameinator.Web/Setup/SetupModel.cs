using System.ComponentModel.DataAnnotations;

namespace SSR_Frameinator.Web.Setup;

/// <summary>Form model for the setup page's connection step.</summary>
public sealed class SetupModel : IValidatableObject
{
    [Required(ErrorMessage = "Enter your Immich server URL.")]
    public string ServerUrl { get; set; } = "";

    [Required(ErrorMessage = "Enter an Immich API key.")]
    public string ApiKey { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(ServerUrl))
        {
            yield break; // [Required] already reports this.
        }

        if (!Uri.TryCreate(ServerUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            yield return new ValidationResult(
                "Use a full address starting with http:// or https://, e.g. http://192.168.1.50:2283",
                [nameof(ServerUrl)]);
        }
    }
}
