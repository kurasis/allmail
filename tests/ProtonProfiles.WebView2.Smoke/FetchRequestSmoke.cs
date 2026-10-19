using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProtonProfiles.App.Browser;
using ProtonProfiles.Core.Diagnostics;

internal static class FetchRequestSmoke
{
    public static async Task RunAsync(Window window, string root)
    {
        var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(root, "fetch-request-lifetime"), new() { ExclusiveUserDataFolderAccess = true });
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
        var grid = new Grid(); window.Content = grid;
        var views = new List<WebView2>();
        var failures = new List<string>(); var diagnostics = new List<Exception>();
        var processing = true;
        using var server = new UaHintsServer();
        try
        {
            var primary = new WebView2(); views.Add(primary); grid.Children.Add(primary);
            await primary.EnsureCoreWebView2Async(environment);
            var core = primary.CoreWebView2;
            var interceptor = ClientHintsRequests.ForCore(core, () => processing,
                reason => { failures.Add(reason); return Task.CompletedTask; }, stripClientHints: false, failureDiagnostic: diagnostics.Add);
            await interceptor.ConfigureAsync();
            string? payload = null;
            var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            string? networkId = null;
            core.GetDevToolsProtocolEventReceiver("Fetch.requestPaused").DevToolsProtocolEventReceived += (_, e) =>
            {
                using var json = JsonDocument.Parse(e.ParameterObjectAsJson);
                if (json.RootElement.GetProperty("request").GetProperty("url").GetString() != server.Uri + "echo?stale=1") return;
                payload = e.ParameterObjectAsJson;
                if (json.RootElement.TryGetProperty("networkId", out var id)) networkId = id.GetString();
                paused.TrySetResult();
            };
            core.GetDevToolsProtocolEventReceiver("Network.loadingFinished").DevToolsProtocolEventReceived += (_, e) =>
            {
                using var json = JsonDocument.Parse(e.ParameterObjectAsJson);
                if (networkId is not null && json.RootElement.GetProperty("requestId").GetString() == networkId) finished.TrySetResult();
            };
            await Navigate(core, server.Uri + "echo?stale=1");
            await paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Require(networkId is not null && payload is not null, "native terminal network correlation");
            var node = JsonNode.Parse(payload!)!;
            var expiredId = node["requestId"]!.GetValue<string>();
            var nativeError = await InvalidContinue(core, expiredId);
            Require(nativeError.HResult == unchecked((int)0x80070057), "expired Fetch ID reproduces user HRESULT 0x80070057");
            await Task.WhenAll(interceptor.HandlePausedAsync("", payload!), interceptor.HandlePausedAsync("", payload!));
            Require(failures.Count == 0, "late duplicate SDK events do not close profile");
            node["requestId"] = expiredId + "-late"; // Force native invalid-ID path with real loadingFinished evidence.
            await interceptor.HandlePausedAsync("", node.ToJsonString());
            Require(failures.Count == 0, "loadingFinished makes an already-terminal continuation error harmless");
            await Navigate(core, server.Uri + "echo?after-terminal=1");
            await Navigate(core, server.Uri + "fetch-redirect");
            Require(core.Source == server.Uri + "echo?redirected=1" && failures.Count == 0, "real redirect hop is not mistaken for duplicate Fetch delivery");

            // FailRequest itself yields to native IPC. A controller/generation may become
            // obsolete during this second await, after the initial error-state checks.
            var retiring = interceptor.HandleFailureAsync("", "invalid-retiring-fetch-fixture", null, nativeError,
                BrowserProtocolOperation.ContinueRequest, false);
            Require(!retiring.IsCompleted, "native failRequest response is pending before retirement");
            processing = false;
            await retiring;
            Require(failures.Count == 0 && diagnostics.Count == 0, "retirement during native failRequest never reports/stops the remaining profile");
            processing = true;

            // Same environment, fourteen controllers, real overlapping aborts and successful requests.
            for (var i = 1; i < 14; i++)
            {
                var view = new WebView2(); views.Add(view); grid.Children.Add(view);
                await view.EnsureCoreWebView2Async(environment);
                await ClientHintsRequests.ForCore(view.CoreWebView2, () => true,
                    reason => { failures.Add(reason); return Task.CompletedTask; }, stripClientHints: false).ConfigureAsync();
                await Navigate(view.CoreWebView2, server.Uri + "echo?tab=" + i);
            }
            await Task.WhenAll(views.Select(view => Evaluate(view.CoreWebView2, """
                (async()=>{
                  const aborted=await Promise.all(Array.from({length:8},()=>{
                    const controller=new AbortController();const result=fetch('/abort',{signal:controller.signal}).then(()=>false,e=>e.name==='AbortError');
                    controller.abort();return result;
                  }));
                  const response=await fetch('/echo?survived=1');
                  return aborted.every(Boolean)&&response.ok;
                })()
                """)));
            Require(failures.Count == 0, "fourteen tabs survive 112 real aborts and subsequent requests");

            var releasedView = views[^1];
            var released = ClientHintsRequests.ForCore(releasedView.CoreWebView2, () => true, null, stripClientHints: false);
            var closing = released.HandleFailureAsync("", "invalid-closing-fetch-fixture", null, nativeError,
                BrowserProtocolOperation.ContinueRequest, false);
            Require(!closing.IsCompleted, "native failure is pending before explicit controller release");
            ClientHintsRequests.Release(releasedView.CoreWebView2);
            ClientHintsRequests.Release(releasedView.CoreWebView2); // Idempotent; browser environment is still alive.
            await closing;
            await released.HandlePausedAsync("", payload!);
            try { await released.ConfigureAsync(); throw new InvalidOperationException("Released interceptor was rearmed."); }
            catch (ObjectDisposedException) { }
            Require(failures.Count == 0 && diagnostics.Count == 0, "released controller ignores late errors and Fetch events even with a live browser PID");
            releasedView.Dispose(); views.Remove(releasedView); grid.Children.Remove(releasedView);

            var held = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.GetDevToolsProtocolEventReceiver("Fetch.requestPaused").DevToolsProtocolEventReceived += (_, e) =>
            {
                using var json = JsonDocument.Parse(e.ParameterObjectAsJson);
                if (json.RootElement.GetProperty("request").GetProperty("url").GetString() == server.Uri + "echo?held=1") held.TrySetResult(e.ParameterObjectAsJson);
            };
            processing = false; // Keep a real request paused before sending the negative control through the handler.
            core.Navigate(server.Uri + "echo?held=1");
            var heldJson = await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var live = JsonNode.Parse(heldJson)!;
            processing = true;
            live["requestId"] = "invalid-live-fetch-fixture";
            live.AsObject().Remove("networkId"); // No terminal evidence: E_INVALIDARG alone MUST NOT be ignored.
            await interceptor.HandlePausedAsync("", live.ToJsonString());
            Require(failures.Count == 1 && diagnostics.Single() is BrowserProtocolException { HResult: unchecked((int)0x80070057), Failure.Operation: BrowserProtocolOperation.ContinueRequest },
                "unknown/live invalid-ID still invokes fail-closed callback and safe operation diagnostics");
            var actual = JsonNode.Parse(heldJson)!;
            await interceptor.HandleFailureAsync("", actual["requestId"]!.GetValue<string>(), actual["networkId"]?.GetValue<string>(), nativeError,
                BrowserProtocolOperation.ContinueRequest, true);
            Require(failures.Count == 2 && diagnostics[^1] is BrowserProtocolException { Failure.BlockRequestSucceeded: true },
                "a successful defensive block of a live request still reports failure; its own loadingFailed must not hide the original protection error");
            Console.WriteLine("PASS: Fetch request lifetime: expired native interception ID reproduces HRESULT 0x80070057; duplicate deliveries and loadingFinished do not disconnect profile; fourteen controllers survive 112 aborts and valid follow-ups; same HRESULT without terminal proof still invokes fail-closed callback. Original 1h52 user session not replayed.");
            Console.WriteLine("PASS: Fetch controller lifetime: retirement while real native failRequest response is pending and explicit idempotent release suppress late failures/events; live invalid-ID and successful defensive block still report protection failure. Original 7h45 user session not replayed.");
        }
        finally
        {
            foreach (var view in views) view.Dispose();
            window.Content = null;
            await exited.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
    }

    private static async Task<Exception> InvalidContinue(CoreWebView2 core, string id)
    {
        try { await core.CallDevToolsProtocolMethodAsync("Fetch.continueRequest", JsonSerializer.Serialize(new { requestId = id })); }
        catch (Exception error) when (error.HResult == unchecked((int)0x80070057)) { return error; }
        throw new InvalidOperationException("Expired Fetch ID unexpectedly continued.");
    }
    private static async Task Navigate(CoreWebView2 core, string address)
    {
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => ready.TrySetResult(e.IsSuccess);
        core.NavigationCompleted += Completed;
        try { core.Navigate(address); Require(await ready.Task.WaitAsync(TimeSpan.FromSeconds(10)), "fixture navigation"); }
        finally { core.NavigationCompleted -= Completed; }
    }
    private static async Task Evaluate(CoreWebView2 core, string expression)
    {
        using var json = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true })).WaitAsync(TimeSpan.FromSeconds(15)));
        Require(!json.RootElement.TryGetProperty("exceptionDetails", out _) && json.RootElement.GetProperty("result").GetProperty("value").GetBoolean(), "native abort/follow-up results");
    }
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException("Fetch lifetime regression: " + message); }
}
