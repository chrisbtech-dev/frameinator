using System.Net;

namespace SSR_Frameinator.Core;

/// <summary>
/// What every Immich call hands back instead of throwing. Check Success, then use Data. When it failed, Message is
/// something you can show a person and StatusCode is what Immich answered with (0 = never reached it).
/// </summary>
public class ServiceResponse<T>
{
    public bool Success { get; set; }
    public T? Data { get; set; }
    public string Message { get; set; } = "";
    public Exception? Exception { get; set; }
    public HttpStatusCode StatusCode { get; set; }

    /// <summary>
    /// Turns the Immich DTO into whatever the app actually wants (an AlbumSummary list, a version string...).
    /// convert only runs when it worked. A failure just carries its StatusCode and Message across, so the services
    /// can read the JSON and map it in one line without an if around every call.
    /// </summary>
    public ServiceResponse<TOut> Map<TOut>(Func<T, TOut> convert) => Success && Data is not null
        ? new() { Success = true, Data = convert(Data), StatusCode = StatusCode, Message = Message }
        : new() { Success = false, StatusCode = StatusCode, Message = Message };
}

/// <summary>Shortcuts, so it's ServiceResponse.Ok(data) or ServiceResponse.Fail&lt;T&gt;(status, message) instead of new-ing one up.</summary>
public static class ServiceResponse
{
    public static ServiceResponse<T> Ok<T>(T data) => new() { Success = true, Data = data };

    public static ServiceResponse<T> Fail<T>(HttpStatusCode status, string message) =>
        new() { Success = false, StatusCode = status, Message = message };
}
