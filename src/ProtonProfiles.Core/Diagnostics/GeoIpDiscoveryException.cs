namespace ProtonProfiles.Core.Diagnostics;

// Closed categories only: no addresses, proxy configuration, response bodies or exception text.
public enum GeoIpDiscoveryReason { NoAddress, InvalidResponse, EvaluationFailed, EvaluationTimedOut }
public enum GeoIpEndpointStatus { Unknown, Success, HttpError, NetworkError, Timeout, InvalidResponse, TooLarge }
public enum GeoIpNetworkError
{
    None, Unknown, ProxyConnectionFailed, ProxyAuthenticationFailed, TunnelConnectionFailed,
    DnsFailed, ConnectionClosed, ConnectionReset, ConnectionTimedOut, InternetDisconnected,
    CertificateError, BlockedByClient, AccessDenied, Aborted,
}

public sealed record GeoIpDiscoveryFailure(GeoIpDiscoveryReason Reason, int Attempts,
    GeoIpEndpointStatus Ipv4Status, GeoIpEndpointStatus Ipv6Status,
    int? Ipv4HttpStatus = null, int? Ipv6HttpStatus = null)
{
    public GeoIpNetworkError Ipv4NetworkError { get; init; }
    public GeoIpNetworkError Ipv6NetworkError { get; init; }
    public bool Ipv4CorsFailure { get; init; }
    public bool Ipv6CorsFailure { get; init; }
    public bool Ipv4RequestObserved { get; init; }
    public bool Ipv6RequestObserved { get; init; }

    public static GeoIpNetworkError ClassifyNetworkError(string? error) => error switch
    {
        "net::ERR_PROXY_CONNECTION_FAILED" => GeoIpNetworkError.ProxyConnectionFailed,
        "net::ERR_INVALID_AUTH_CREDENTIALS" or "net::ERR_PROXY_AUTH_UNSUPPORTED" => GeoIpNetworkError.ProxyAuthenticationFailed,
        "net::ERR_TUNNEL_CONNECTION_FAILED" or "net::ERR_NO_SUPPORTED_PROXIES" => GeoIpNetworkError.TunnelConnectionFailed,
        "net::ERR_NAME_NOT_RESOLVED" => GeoIpNetworkError.DnsFailed,
        "net::ERR_CONNECTION_CLOSED" => GeoIpNetworkError.ConnectionClosed,
        "net::ERR_CONNECTION_RESET" => GeoIpNetworkError.ConnectionReset,
        "net::ERR_CONNECTION_TIMED_OUT" or "net::ERR_TIMED_OUT" => GeoIpNetworkError.ConnectionTimedOut,
        "net::ERR_INTERNET_DISCONNECTED" => GeoIpNetworkError.InternetDisconnected,
        "net::ERR_BLOCKED_BY_CLIENT" or "net::ERR_BLOCKED_BY_ADMINISTRATOR" => GeoIpNetworkError.BlockedByClient,
        "net::ERR_ACCESS_DENIED" => GeoIpNetworkError.AccessDenied,
        "net::ERR_ABORTED" => GeoIpNetworkError.Aborted,
        not null when error.StartsWith("net::ERR_CERT_", StringComparison.Ordinal) => GeoIpNetworkError.CertificateError,
        _ => GeoIpNetworkError.Unknown,
    };
}

public sealed class GeoIpDiscoveryException : IOException
{
    public GeoIpDiscoveryFailure Failure { get; }
    public ProxyRelayFailure? ObservedRelayFailure { get; }

    public GeoIpDiscoveryException(GeoIpDiscoveryFailure failure, ProxyRelayFailure? observed = null) : base(observed is null
        ? "Не удалось определить IP выхода для автоматического часового пояса. Проверьте соединение, прокси и доступность сервисов определения IP."
        : ProxyConnectionMessages.Describe(observed))
    {
        Failure = failure;
        ObservedRelayFailure = observed;
    }
}
