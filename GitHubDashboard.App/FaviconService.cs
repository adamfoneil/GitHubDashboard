using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GitHubDashboard.App;

internal sealed class FaviconService
{
    private static readonly HttpClient Client = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly SemaphoreSlim Requests = new(6);
    private readonly Dictionary<Uri, Task<FaviconResult>> cache = new();

    public Task<FaviconResult> GetAsync(Uri uri)
    {
        if (!cache.TryGetValue(uri, out var result))
            cache[uri] = result = LoadAsync(uri);
        return result;
    }

    private static async Task<FaviconResult> LoadAsync(Uri uri)
    {
        await Requests.WaitAsync().ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var token = timeout.Token;
            var candidates = new List<Uri>();
            using (var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                var pageUri = response.RequestMessage?.RequestUri ?? uri;
                if (response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType is "text/html" or "application/xhtml+xml")
                {
                    var html = Encoding.UTF8.GetString(await ReadLimitedAsync(response.Content, 256 * 1024, token).ConfigureAwait(false));
                    candidates.AddRange(FindIcons(html, pageUri).Distinct().Take(7));
                }
                candidates.Add(new Uri(pageUri, "/favicon.ico"));
            }

            string? failure = null;
            foreach (var candidate in candidates.Distinct())
            {
                if (!IsHttpUri(candidate)) continue;
                try
                {
                    using var response = await Client.GetAsync(candidate, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode) continue;
                    var bytes = await ReadLimitedAsync(response.Content, 1024 * 1024, token).ConfigureAwait(false);
                    using var stream = new MemoryStream(bytes);
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var image = decoder.Frames[0];
                    image.Freeze();
                    return new(image, null);
                }
                catch (Exception ex) when (ex is HttpRequestException or NotSupportedException or FileFormatException or
                                           IOException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
                {
                    Trace.TraceWarning("Could not load favicon at {0}: {1}", candidate, ex.Message);
                    failure = ex.Message;
                }
            }
            return new(null, failure is null ? "No supported favicon was found." : $"Favicon unavailable: {failure}");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException)
        {
            Trace.TraceWarning("Could not load favicon for {0}: {1}", uri, ex.Message);
            return new(null, $"Favicon unavailable: {ex.Message}");
        }
        finally { Requests.Release(); }
    }

    private static IEnumerable<Uri> FindIcons(string html, Uri pageUri)
    {
        foreach (Match tag in Regex.Matches(html, @"<link\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            string? rel = null;
            string? href = null;
            foreach (Match attribute in Regex.Matches(tag.Value, "(?<name>[a-zA-Z][a-zA-Z0-9:-]*)\\s*=\\s*(?:\"(?<value>[^\"]*)\"|'(?<value>[^']*)'|(?<value>[^\\s>]+))"))
            {
                var value = WebUtility.HtmlDecode(attribute.Groups["value"].Value);
                if (attribute.Groups["name"].Value.Equals("rel", StringComparison.OrdinalIgnoreCase)) rel = value;
                if (attribute.Groups["name"].Value.Equals("href", StringComparison.OrdinalIgnoreCase)) href = value;
            }
            if (rel is not null && rel.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Any(value => value.Equals("icon", StringComparison.OrdinalIgnoreCase)) &&
                !string.IsNullOrWhiteSpace(href) && Uri.TryCreate(pageUri, href, out var icon) && IsHttpUri(icon))
                yield return icon;
        }
    }

    private static bool IsHttpUri(Uri uri) =>
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && string.IsNullOrEmpty(uri.UserInfo);

    private static async Task<byte[]> ReadLimitedAsync(HttpContent content, int limit, CancellationToken token)
    {
        await using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (output.Length < limit)
        {
            var read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, limit - output.Length)), token).ConfigureAwait(false);
            if (read == 0) break;
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
}

internal sealed record FaviconResult(ImageSource? Image, string? Message);
