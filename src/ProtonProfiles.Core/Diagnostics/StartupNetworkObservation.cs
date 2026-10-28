using System.Text.Json;

namespace ProtonProfiles.Core.Diagnostics;

public sealed record StartupRequestFailure(bool RequestObserved, int? HttpStatus,
    GeoIpNetworkError NetworkError, bool CorsFailure);

/// <summary>Short-lived CDP observation. URLs/IDs stay in memory and never enter the snapshot.</summary>
public sealed class StartupNetworkObservation(params string[] addresses)
{
    private readonly string?[] _keys = addresses.Select(Key).ToArray();
    private readonly Dictionary<string, int> _requests = new(StringComparer.Ordinal);
    private readonly StartupRequestFailure[] _values = addresses.Select(_ => Empty).ToArray();
    private static StartupRequestFailure Empty => new(false, null, GeoIpNetworkError.None, false);
    public StartupRequestFailure this[int index] => _values[index];
    public void Reset()
    {
        _requests.Clear();
        for (var i = 0; i < _values.Length; i++) _values[i] = Empty;
    }

    private static string? Key(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0
        ? $"{uri.Scheme}://{uri.IdnHost.ToLowerInvariant()}:{uri.Port}{uri.PathAndQuery}" : null;

    public void Observe(string eventName, string raw)
    {
        // Diagnostics must not turn an unexpected native event shape into a new startup failure.
        try
        {
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;
            if (!root.TryGetProperty("requestId", out var idValue) || idValue.GetString() is not { } id) return;
            if (eventName == "Network.requestWillBeSent")
            {
                var key = Key(root.GetProperty("request").GetProperty("url").GetString());
                var family = key is null ? -1 : Array.IndexOf(_keys, key);
                if (family >= 0 && _requests.Count < 32)
                { _requests[id] = family; _values[family] = _values[family] with { RequestObserved = true }; }
            }
            if (!_requests.TryGetValue(id, out var index)) return;
            if (eventName == "Network.loadingFailed")
                _values[index] = _values[index] with
                {
                    NetworkError = GeoIpDiscoveryFailure.ClassifyNetworkError(root.GetProperty("errorText").GetString()),
                    CorsFailure = root.TryGetProperty("corsErrorStatus", out _),
                };
            JsonElement status;
            if ((eventName == "Network.responseReceivedExtraInfo" && root.TryGetProperty("statusCode", out status)
                || eventName == "Network.responseReceived" && root.GetProperty("response").TryGetProperty("status", out status))
                && status.TryGetInt32(out var code) && code is >= 100 and <= 599)
                _values[index] = _values[index] with { HttpStatus = code };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { }
    }
}
