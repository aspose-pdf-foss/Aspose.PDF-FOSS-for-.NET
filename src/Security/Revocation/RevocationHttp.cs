using System.Net.Http;
using System.Net.Http.Headers;

namespace Aspose.Pdf.Security;

/// <summary>One HTTP exchange of a revocation check, bounded by the caller's timeout: a POST of DER (an OCSP
/// request) or a GET (a CRL). Null for any failure: no connection, a timeout, a non-success status.</summary>
internal static class RevocationHttp
{
    // One shared client; the timeout is per request through its cancellation token.
    private static readonly HttpClient Http = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    /// <summary>An exchange that stands in for the network on the thread that sets it - a responder a test runs in
    /// memory: given the URL and the body posted (null for a GET), it gives the answer, or null for none.</summary>
    [ThreadStatic]
    internal static Func<string, byte[]?, byte[]?>? Exchange;

    public static byte[]? Fetch(string url, byte[]? postBody, string? contentType, int timeoutMs)
    {
        if (Exchange is { } standIn) return standIn(url, postBody);
        try
        {
            using var message = new HttpRequestMessage(postBody is null ? HttpMethod.Get : HttpMethod.Post, url);
            if (postBody is not null)
            {
                message.Content = new ByteArrayContent(postBody);
                if (contentType is not null) message.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            }
            using var cancel = new System.Threading.CancellationTokenSource(Math.Max(1, timeoutMs));
            using var response = Http.SendAsync(message, HttpCompletionOption.ResponseContentRead, cancel.Token)
                .GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode) return null;
            return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }
}
