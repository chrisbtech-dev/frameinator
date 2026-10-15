using System.Net;

namespace SSR_Frameinator.Core;

public class ServiceResponse<T>
{
    public bool Success { get; set; }
    public T? Data { get; set; }
    public string Message { get; set; } = "";
    public Exception? Exception { get; set; }
    public HttpStatusCode StatusCode { get; set; }
}