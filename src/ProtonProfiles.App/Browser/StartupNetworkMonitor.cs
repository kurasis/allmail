using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using ProtonProfiles.Core.Diagnostics;

namespace ProtonProfiles.App.Browser;

/// <summary>Observes startup only; never disables Network used by other profile guards.</summary>
internal sealed class StartupNetworkMonitor : IDisposable
{
    private readonly List<(CoreWebView2DevToolsProtocolEventReceiver Receiver, EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> Handler)> _handlers = [];
    public StartupNetworkObservation Observation { get; }

    public StartupNetworkMonitor(CoreWebView2 core, params string[] addresses)
    {
        Observation = new(addresses);
        foreach (var name in new[] { "Network.requestWillBeSent", "Network.loadingFailed", "Network.responseReceived", "Network.responseReceivedExtraInfo" })
        {
            var receiver = core.GetDevToolsProtocolEventReceiver(name);
            EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> handler = (_, e) =>
            {
                if (string.IsNullOrEmpty(e.SessionId)) Observation.Observe(name, e.ParameterObjectAsJson);
            };
            receiver.DevToolsProtocolEventReceived += handler;
            _handlers.Add((receiver, handler));
        }
    }

    public void Dispose()
    {
        foreach (var (receiver, handler) in _handlers)
        {
            try { receiver.DevToolsProtocolEventReceived -= handler; }
            catch (Exception e) when (e is COMException or ObjectDisposedException or InvalidOperationException) { }
        }
        _handlers.Clear();
    }
}
