using System.Net.Http;
using System.Net.Http.Headers;

namespace Aspose.Pdf.Security;

/// <summary>One HTTP exchange of a revocation check, bounded by the caller's timeout: a POST of DER (an OCSP
/// request) or a GET (a CRL). Null for any failure: no connection, a timeout, a non-success status.</summary>
internal static class RevocationHttp
{
    // One shared client; the timeout is per request through its cancellation token.
    private static readonly HttpClient Http = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    public static byte[]? Fetch(string url, byte[]? postBody, string? contentType, int timeoutMs)
    {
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
