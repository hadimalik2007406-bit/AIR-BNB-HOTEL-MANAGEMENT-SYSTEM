namespace Solene.Services;

/// <summary>An error the UI can show as-is. Carries the HTTP status to return.</summary>
public class ApiException : Exception
{
    public int StatusCode { get; }
    public ApiException(string message, int status = 400) : base(message) => StatusCode = status;
}
