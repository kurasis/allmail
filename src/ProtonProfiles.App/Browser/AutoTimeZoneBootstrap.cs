using System.Net;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using ProtonProfiles.Core.Diagnostics;
using ProtonProfiles.Core.Privacy;

namespace ProtonProfiles.App.Browser;

/// <summary>Only our expression runs on the initial blank page. Fetch uses this controller's proxy and authentication.</summary>
internal static class AutoTimeZoneBootstrap
{
    internal static async Task<IPAddress[]> DiscoverAsync(CoreWebView2 core, CancellationToken cancellationToken = default,
        string ipv4Url = "https://api.ipify.org?format=json", string ipv6Url = "https://api6.ipify.org?format=json")
    {
        if (core.Source != "about:blank") throw new InvalidOperationException("Автоопределение должно выполняться до открытия сайта.");
        var expression = $$"""
            (async()=>await Promise.all({{JsonSerializer.Serialize(new[] { ipv4Url, ipv6Url })}}.map(async(url)=>{
              const abort=new AbortController(),timer=setTimeout(()=>abort.abort(),8000);
              try {
                const response=await fetch(url,{signal:abort.signal,credentials:'omit',cache:'no-store',redirect:'error',referrerPolicy:'no-referrer'});
                if(!response.ok)return {status:'HttpError',httpStatus:response.status};
                const stream=response.body.getReader(),decoder=new TextDecoder();let text='',size=0;
                while(true){const {done,value}=await stream.read();if(done)break;size+=value.length;if(size>1024){await stream.cancel();return {status:'TooLarge'};}text+=decoder.decode(value,{stream:true});}
                text+=decoder.decode();let ip;
                try{ip=JSON.parse(text).ip;}catch{return {status:'InvalidResponse'};}
                return typeof ip==='string'&&ip.length<=45?{status:'Success',ip}:{status:'InvalidResponse'};
              }catch{return {status:abort.signal.aborted?'Timeout':'NetworkError'};}finally{clearTimeout(timer);}
            })))()
            """;
        await core.CallDevToolsProtocolMethodAsync("Network.setBypassServiceWorker", "{\"bypass\":true}");
        var requests = core.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent");
        var failures = core.GetDevToolsProtocolEventReceiver("Network.loadingFailed");
        var requestFamilies = new Dictionary<string, int>(StringComparer.Ordinal);
        var networkErrors = new GeoIpNetworkError[2];
        var corsFailures = new bool[2];
        void Requested(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.SessionId)) return;
            using var json = JsonDocument.Parse(e.ParameterObjectAsJson);
            var request = json.RootElement.GetProperty("request");
            var url = request.GetProperty("url").GetString();
            var family = url == ipv4Url ? 0 : url == ipv6Url ? 1 : -1;
            if (family >= 0 && json.RootElement.GetProperty("requestId").GetString() is { } id)
                requestFamilies[id] = family;
        }
        void Failed(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.SessionId)) return;
            using var json = JsonDocument.Parse(e.ParameterObjectAsJson);
            var root = json.RootElement;
            if (root.GetProperty("requestId").GetString() is not { } id || !requestFamilies.TryGetValue(id, out var family)) return;
            networkErrors[family] = GeoIpDiscoveryFailure.ClassifyNetworkError(root.GetProperty("errorText").GetString());
            corsFailures[family] = root.TryGetProperty("corsErrorStatus", out _);
        }
        requests.DevToolsProtocolEventReceived += Requested;
        failures.DevToolsProtocolEventReceived += Failed;
        try
        {
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{\"maxTotalBufferSize\":0,\"maxResourceBufferSize\":0,\"maxPostDataSize\":0}");
            for (var attempt = 1; ; attempt++)
            {
                requestFamilies.Clear();
                Array.Clear(networkErrors);
                Array.Clear(corsFailures);
                cancellationToken.ThrowIfCancellationRequested();
                if (core.Source != "about:blank") throw new InvalidOperationException("Автоопределение должно выполняться до открытия сайта.");
                string raw;
                try
                {
                    raw = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                    { expression, awaitPromise = true, returnByValue = true })).WaitAsync(TimeSpan.FromSeconds(12), cancellationToken);
                }
                catch (TimeoutException)
                {
                    // The pending evaluation may still be running. Do not start a second evaluation over it.
                    throw new GeoIpDiscoveryException(new(GeoIpDiscoveryReason.EvaluationTimedOut, attempt,
                        GeoIpEndpointStatus.Unknown, GeoIpEndpointStatus.Unknown));
                }
                try { return ReadAddresses(raw, attempt); }
                catch (GeoIpDiscoveryException e) when (attempt == 1 && CanRetry(e.Failure))
                {
                    // A bounded retry through this same controller, proxy and authentication only.
                    await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
                }
            }
        }
        catch (GeoIpDiscoveryException e)
        {
            throw new GeoIpDiscoveryException(e.Failure with
            {
                Ipv4NetworkError = networkErrors[0], Ipv6NetworkError = networkErrors[1],
                Ipv4CorsFailure = corsFailures[0], Ipv6CorsFailure = corsFailures[1],
            });
        }
        finally
        {
            requests.DevToolsProtocolEventReceived -= Requested;
            failures.DevToolsProtocolEventReceived -= Failed;
        }
    }

    private static bool CanRetry(GeoIpDiscoveryFailure failure) => failure.Reason == GeoIpDiscoveryReason.NoAddress
        && Transient(failure.Ipv4Status, failure.Ipv4HttpStatus) && Transient(failure.Ipv6Status, failure.Ipv6HttpStatus);

    private static bool Transient(GeoIpEndpointStatus status, int? httpStatus) => status is GeoIpEndpointStatus.NetworkError or GeoIpEndpointStatus.Timeout
        || status == GeoIpEndpointStatus.HttpError && httpStatus is 408 or 425 or 429 or >= 500;

    private static IPAddress[] ReadAddresses(string raw, int attempt)
    {
        using var document = JsonDocument.Parse(raw);
        if (document.RootElement.ValueKind != JsonValueKind.Object || document.RootElement.TryGetProperty("exceptionDetails", out _)
            || !document.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object
            || !result.TryGetProperty("value", out var values)
            || values.ValueKind != JsonValueKind.Array || values.GetArrayLength() != 2)
            throw new GeoIpDiscoveryException(new(GeoIpDiscoveryReason.EvaluationFailed, attempt,
                GeoIpEndpointStatus.Unknown, GeoIpEndpointStatus.Unknown));
        var addresses = new List<IPAddress>();
        var statuses = new GeoIpEndpointStatus[2];
        var httpStatuses = new int?[2];
        for (var index = 0; index < 2; index++)
        {
            var value = values[index];
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("status", out var status)
                || status.ValueKind != JsonValueKind.String
                || !Enum.TryParse<GeoIpEndpointStatus>(status.GetString(), out statuses[index]) || !Enum.IsDefined(statuses[index]))
                throw new GeoIpDiscoveryException(new(GeoIpDiscoveryReason.InvalidResponse, attempt,
                    GeoIpEndpointStatus.Unknown, GeoIpEndpointStatus.Unknown));
            if (statuses[index] == GeoIpEndpointStatus.HttpError && value.TryGetProperty("httpStatus", out var http)
                && http.ValueKind == JsonValueKind.Number && http.TryGetInt32(out var code) && code is >= 100 and <= 599) httpStatuses[index] = code;
            if (statuses[index] != GeoIpEndpointStatus.Success) continue;
            if (!value.TryGetProperty("ip", out var address) || address.ValueKind != JsonValueKind.String
                || !IPAddress.TryParse(address.GetString(), out var ip)
                || !GeoIpTimeZoneDatabase.IsPublic(ip)
                || ip.AddressFamily != (index == 0 ? System.Net.Sockets.AddressFamily.InterNetwork : System.Net.Sockets.AddressFamily.InterNetworkV6))
                throw new GeoIpDiscoveryException(new(GeoIpDiscoveryReason.InvalidResponse, attempt,
                    GeoIpEndpointStatus.Unknown, GeoIpEndpointStatus.Unknown));
            addresses.Add(ip);
        }
        if (addresses.Count == 0) throw new GeoIpDiscoveryException(new(GeoIpDiscoveryReason.NoAddress, attempt,
            statuses[0], statuses[1], httpStatuses[0], httpStatuses[1]));
        return addresses.ToArray();
    }
}
