using System.Net;
using System.Net.Sockets;
using AngleSharp.Html.Parser;
using DeskManager.Core.Domain;
using DeskManager.Core.Resources;

namespace DeskManager.Infrastructure.Resources;

public sealed class PublicWebResourceReader : IResourceContentReader, IDisposable
{
    private const int MaximumResponseBytes = 2 * 1024 * 1024;
    private readonly ResourceAuthorizationSession _authorizationSession;
    private readonly HttpClient _httpClient;

    public PublicWebResourceReader(ResourceAuthorizationSession authorizationSession, TimeSpan timeout)
    {
        _authorizationSession = authorizationSession;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectCallback = ConnectPublicAsync,
        };
        _httpClient = new HttpClient(handler) { Timeout = timeout };
    }

    public async Task<ResourceReadResult> ReadApprovedAsync(ApprovedResource approved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approved);
        if (!approved.IsApproved
            || !_authorizationSession.IsApproved(approved.PlanningSessionId, approved.Resource.Id)
            || approved.Resource.Kind != ResourceKind.Url
            || approved.Resource.Url is null)
        {
            throw new DomainRuleException("ResourceNotApproved", "URL is not approved for this planning session.");
        }

        var current = approved.Resource.Url;
        for (var redirect = 0; redirect <= 5; redirect++)
        {
            await ValidatePublicUriAsync(current, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (IsRedirect(response.StatusCode))
            {
                if (redirect == 5 || response.Headers.Location is null)
                {
                    throw new HttpRequestException("Public resource redirect limit was exceeded.");
                }

                current = response.Headers.Location.IsAbsoluteUri
                    ? response.Headers.Location
                    : new Uri(current, response.Headers.Location);
                continue;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new HttpRequestException("Public resource requires authentication.");
            }

            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaximumResponseBytes)
            {
                throw new HttpRequestException("Public resource exceeds the response size limit.");
            }

            await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var limited = new MemoryStream();
            var buffer = new byte[81920];
            while (true)
            {
                var read = await responseStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (limited.Length + read > MaximumResponseBytes)
                {
                    throw new HttpRequestException("Public resource exceeds the response size limit.");
                }

                await limited.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            limited.Position = 0;
            var document = await new HtmlParser().ParseDocumentAsync(limited, cancellationToken).ConfigureAwait(false);
            foreach (var element in document.QuerySelectorAll("script,style,noscript,iframe,object,embed"))
            {
                element.Remove();
            }

            var text = string.Join(' ', document.Body?.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? []);
            var truncated = text.Length > approved.MaximumCharacters;
            return new ResourceReadResult(
                approved.Resource.Id,
                truncated ? text[..approved.MaximumCharacters] : text,
                truncated,
                truncated ? "Content was truncated to the approved request budget." : null,
                new Dictionary<string, string> { ["finalUrl"] = current.AbsoluteUri });
        }

        throw new InvalidOperationException("Redirect loop terminated unexpectedly.");
    }

    public void Dispose() => _httpClient.Dispose();

    internal static async Task ValidatePublicUriAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!uri.IsAbsoluteUri
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Only public HTTP/HTTPS URLs without credentials are allowed.");
        }

        var addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0 || addresses.Any(IsNonPublicAddress))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "URL resolves to a non-public network target.");
        }
    }

    internal static bool IsNonPublicAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast)
        {
            return true;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var ipv6 = address.GetAddressBytes();
            return address.Equals(IPAddress.IPv6Any)
                || address.Equals(IPAddress.IPv6None)
                || (ipv6[0] & 0xFE) == 0xFC;
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return true;
        }

        var bytes = address.GetAddressBytes();
        return bytes[0] is 0 or 10 or 127
            || (bytes[0] == 169 && bytes[1] == 254)
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || bytes[0] >= 224;
    }

    private static async ValueTask<Stream> ConnectPublicAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0 || addresses.Any(IsNonPublicAddress))
        {
            throw new HttpRequestException("Connection target is not public.");
        }

        var socket = new Socket(addresses[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(addresses[0], context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.RedirectMethod
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
