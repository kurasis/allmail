using System.Text.Json;
using System.Runtime.CompilerServices;
using Microsoft.Web.WebView2.Core;
using ProtonProfiles.Core.Privacy;
using ProtonProfiles.Core.Diagnostics;

namespace ProtonProfiles.App.Browser;

/// <summary>Strip generated client hints at native Fetch interception before transport.</summary>
internal sealed class ClientHintsRequests
{
    private readonly CoreWebView2 _core;
    private readonly Func<bool> _current;
    private readonly Func<string,Task>? _onFailure;
    private Action<Exception>? _failureDiagnostic;
    private readonly HashSet<string> _sessions = [];
    private readonly FetchRequestTracker _requests = new();
    private static readonly ConditionalWeakTable<CoreWebView2,ClientHintsRequests> Instances = new();
    private bool _stripClientHints;
    private bool _collectorConfigured;
    private bool _closed;
    public void EnableCollector() => _collectorConfigured=true;
    internal static void Release(CoreWebView2? core)
    {
        if (core is null || !Instances.TryGetValue(core, out var instance)) return;
        instance._closed = true;
        instance._sessions.Clear();
    }
    public static ClientHintsRequests ForCore(CoreWebView2 core,Func<bool> current,Func<string,Task>? onFailure,bool stripClientHints=true,
        Action<Exception>? failureDiagnostic=null)
    {
        var instance=Instances.GetValue(core,c=>new ClientHintsRequests(c,current,onFailure));
        instance._stripClientHints |= stripClientHints;
        if (failureDiagnostic is not null) instance._failureDiagnostic = failureDiagnostic;
        return instance;
    }
    private ClientHintsRequests(CoreWebView2 core,Func<bool> current,Func<string,Task>? onFailure)
    {
        _core=core;
        _current=()=>{try{return !_closed && current() && core.BrowserProcessId>0;}catch{return false;}};
        _onFailure=onFailure;
        core.GetDevToolsProtocolEventReceiver("Fetch.requestPaused").DevToolsProtocolEventReceived += Paused;
        foreach (var name in new[] { "Network.loadingFailed", "Network.loadingFinished" })
            core.GetDevToolsProtocolEventReceiver(name).DevToolsProtocolEventReceived += (_,e) =>
        {
            if (!_current()) return;
            var session = e.SessionId;
            if (!_sessions.Contains(session)) return;
            using var document=JsonDocument.Parse(e.ParameterObjectAsJson);
            var id=document.RootElement.GetProperty("requestId").GetString();
            if (id is not null) _requests.NetworkTerminated(session, id);
        };
    }
    public async Task ConfigureAsync(string? session=null)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (_sessions.Contains(session ?? "")) return;
        _sessions.Add(session ?? "");
        await CallAsync(session,"Network.enable","{\"maxTotalBufferSize\":0,\"maxResourceBufferSize\":0,\"maxPostDataSize\":0}");
        await CallAsync(session,"Fetch.enable","{\"patterns\":[{\"urlPattern\":\"*\",\"requestStage\":\"Request\"}]}");
    }
    public void Forget(string session)
    {
        _sessions.Remove(session);
        _requests.Forget(session);
    }
    private Task<string> CallAsync(string? session,string method,string arguments) => string.IsNullOrEmpty(session)
        ? _core.CallDevToolsProtocolMethodAsync(method,arguments)
        : _core.CallDevToolsProtocolMethodForSessionAsync(session,method,arguments);
    private async void Paused(object? sender,CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        // Do not retain COM event args across awaits: a controller/target can disappear during navigation.
        if (!_current()) return;
        var session = e.SessionId;
        if (!_sessions.Contains(session)) return;
        string json;
        try { json = e.ParameterObjectAsJson; }
        catch (Exception error)
        {
            await HandleFailureAsync(session, null, null, error, BrowserProtocolOperation.ReadPausedRequest, false);
            return;
        }
        await HandlePausedAsync(session, json);
    }

    internal async Task HandlePausedAsync(string session, string json)
    {
        if (!_sessions.Contains(session) || !_current()) return;
        string? requestId=null,networkId=null;
        var registered = false;
        var headersChanged = false;
        var operation = BrowserProtocolOperation.ReadPausedRequest;
        try
        {
            using var document=JsonDocument.Parse(json);
            var root=document.RootElement;
            requestId=root.GetProperty("requestId").GetString()!;
            if (!_requests.TryBegin(session, requestId)) return;
            registered = true;
            if (root.TryGetProperty("networkId",out var network)) networkId=network.GetString();
            var request=root.GetProperty("request");
            var original=request.GetProperty("headers").EnumerateObject().ToArray();
            var collectorSource=_collectorConfigured && FingerprintProbePage.IsPageUri(_core.Source);
            var diagnostic=request.GetProperty("method").GetString()=="GET" && collectorSource
                && original.Any(p=>p.Name.Equals("Origin",StringComparison.OrdinalIgnoreCase)&&p.Value.GetString()==$"https://{FingerprintProbePage.Host}");
            var requiresOrigin=Uri.TryCreate(request.GetProperty("url").GetString(),UriKind.Absolute,out var uri)
                && uri is {Scheme:"https",IsDefaultPort:true} && uri.Host is "api.ipify.org" or "api6.ipify.org";
            var internalOrigin=original.Any(p=>p.Name.Equals("Origin",StringComparison.OrdinalIgnoreCase)
                && InternalPageHeaders.IsInternalUri(p.Value.GetString())) && !(diagnostic && requiresOrigin);
            var internalReferer=original.Any(p=>p.Name.Equals("Referer",StringComparison.OrdinalIgnoreCase)
                && InternalPageHeaders.IsInternalUri(p.Value.GetString()));
            // A missing Referer in an overridden header list can be regenerated by
            // Chromium from request referrer state. Explicitly clear that state only
            // for reserved internal addresses; ordinary site referrers stay intact.
            var clearReferer=internalReferer || internalOrigin && !collectorSource;
            bool Remove(JsonProperty header) => _stripClientHints && StandardFingerprintPrivacy.IsClientHintHeader(header.Name)
                || internalOrigin && header.Name.Equals("Origin",StringComparison.OrdinalIgnoreCase)
                || diagnostic && (header.Name.Equals("Referer",StringComparison.OrdinalIgnoreCase)
                    || !requiresOrigin && header.Name.Equals("Origin",StringComparison.OrdinalIgnoreCase));
            // Do not log URLs, header values, cookies or authorization data.
            var headers=original.Where(p=>!Remove(p) && !(clearReferer && p.Name.Equals("Referer",StringComparison.OrdinalIgnoreCase)))
                .Select(p=>new {name=p.Name,value=p.Value.GetString()}).ToList();
            if(clearReferer) headers.Add(new {name="Referer",value=(string?)""});
            headersChanged = original.Any(Remove) || clearReferer;
            var arguments=headersChanged
                ? JsonSerializer.Serialize(new {requestId,headers})
                : JsonSerializer.Serialize(new {requestId});
            operation = BrowserProtocolOperation.ContinueRequest;
            await CallAsync(session,"Fetch.continueRequest",arguments).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch(Exception ex)
        {
            await HandleFailureAsync(session, requestId, networkId, ex, operation, headersChanged);
        }
        finally
        {
            if (registered && requestId is not null) _requests.Complete(session, requestId);
        }
    }
    internal async Task HandleFailureAsync(string session, string? requestId, string? networkId, Exception ex,
        BrowserProtocolOperation operation, bool headersChanged)
    {
        if (!_current() || !_sessions.Contains(session)) return;
        // Pages routinely abort requests. An already-terminal request cannot
        // send unfiltered headers and must not cause a profile disconnect.
        if (_requests.IsTerminal(session, networkId)) return;
        if (networkId is not null)
        {
            // Let queued loadingFailed/loadingFinished notifications reach the UI
            // before treating a failed continuation as a live protocol error.
            await Task.Delay(100);
            if (!_current() || !_sessions.Contains(session) || _requests.IsTerminal(session, networkId)) return;
        }
        var blocked = false;
        int? blockHResult = null;
        if (requestId is not null)
            try { await CallAsync(session,"Fetch.failRequest",JsonSerializer.Serialize(new {requestId,errorReason="BlockedByClient"})).WaitAsync(TimeSpan.FromSeconds(5)); blocked = true; }
            catch (Exception blockError) { blockHResult = blockError.HResult; }
        // Closing a controller can finish the pending command asynchronously. Revalidate
        // AFTER that await, before reporting/stopping the rest of the profile. A terminal
        // event caused by our own successful block is not evidence of an earlier cancellation.
        if (!_current() || !_sessions.Contains(session) || !blocked && _requests.IsTerminal(session, networkId)) return;
        if (_onFailure is not null)
            try
            {
                // The report receives the exception's numeric HRESULT, never its request-bearing message.
                try { _failureDiagnostic?.Invoke(new BrowserProtocolException(ex,
                    new(operation, headersChanged, networkId is not null, session.Length > 0, blocked)
                    { BlockRequestHResult = blockHResult })); }
                catch { /* Reporting must not prevent fail-closed cleanup. */ }
                await _onFailure("Не удалось ограничить HTTP Client Hints: " + ex.Message);
            }
            catch { /* Host teardown must not escape the async event handler. */ }
    }

}
