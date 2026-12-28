using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ProtonProfiles.App;
using ProtonProfiles.App.Browser;
using ProtonProfiles.App.Dialogs;
using ProtonProfiles.Core;
using ProtonProfiles.Core.Credentials;
using ProtonProfiles.Core.Diagnostics;
using ProtonProfiles.Core.Lifecycle;
using ProtonProfiles.Core.Model;
using ProtonProfiles.Core.Navigation;
using ProtonProfiles.Core.Permissions;
using ProtonProfiles.Core.Persistence;
using ProtonProfiles.Core.Privacy;
using ProtonProfiles.Core.Storage;

internal static class ProfileCrashSmoke
{
    public static async Task RunAsync(string root, string runtimeVersion)
    {
        var paths = new ManagedPaths(Path.Combine(root, "profile-crash-reports")); paths.EnsureBaseDirectories();
        var repository = new SqliteProfileRepository(paths.DatabasePath, paths.BackupsRoot);
        var credentials = new InMemoryCredentialStore(); var permissions = new PermissionPolicy(repository);
        var catalog = new ProfileCatalog(repository, credentials);
        using var updater = new MailfudGeoIpUpdater(paths);
        using var site = new GeoIpTimeZoneSmoke.IpServer(false, html: true);
        catalog.Create("private-crash-profile", "private@example.invalid", "#0060DF", out var created);
        var profile = ProfileStartPage.WithUrl(created!, $"http://127.0.0.1:{site.Port}/index?token=private-token");
        repository.Update(profile);
        var shell = new MainWindow(paths, repository, catalog, credentials, permissions, runtimeVersion, updater)
            { ShowInTaskbar = false, Left = -10000, Top = -10000 };
        var engine = new WebView2Engine(shell, paths, permissions, new NavigationPolicy(), credentials);
        shell.Initialize(engine); shell.Show();
        var lifecycle = (ProfileLifecycleService)typeof(MainWindow).GetField("_lifecycle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shell)!;
        var notices = new List<ProfileCrashNotification>();
        engine.ProfileCrashed += _ => throw new InvalidOperationException("subscriber fixture");
        engine.ProfileCrashed += notices.Add;
        var store = new ProfileCrashReportStore(paths);
        WebView2Session Session() => (WebView2Session)lifecycle.GetSession(profile.Id)!;
        async Task Open()
        {
            Require((await lifecycle.OpenAsync(profile.Id)).Outcome == OpenOutcome.Opened, "profile opens/reopens");
            await Loaded(Session());
        }
        void CloseDialogs()
        {
            foreach (var window in Application.Current.Windows.OfType<ProfileCrashWindow>().ToArray())
            {
                Require(Buttons(window).Single(b => Equals(b.Content, "Закрыть")).IsEnabled, "keyboard-accessible close button");
                window.Close();
            }
        }
        async Task WaitNotice(int count, bool saved)
        {
            await Until(() => notices.Count >= count && Application.Current.Windows.OfType<ProfileCrashWindow>().Any());
            Require(notices.Count == count, "one notification for each incident");
            Require(saved ? notices[^1].ReportPath is { } file && File.Exists(file) : notices[^1].ReportPath is null && notices[^1].SaveError is not null,
                "report result accurately reflects disk state");
            var dialog = Application.Current.Windows.OfType<ProfileCrashWindow>().Single();
            Require(Buttons(dialog).Single(b => Equals(b.Content, "Открыть отчёт")).IsEnabled == saved, "open report button reflects save result");
        }
        async Task KillBrowser()
        {
            using (var victim = Process.GetProcessById(Session().BrowserProcessId!.Value)) victim.Kill(); // Exact owned fixture PID only.
            await Until(() => lifecycle.GetState(profile.Id).Phase == LifecyclePhase.Closed);
        }
        try
        {
            await Open();
            var closingSession = Session();
            var closingTab = await engine.OpenTabAsync(closingSession) ?? throw new InvalidOperationException("closing-tab error fixture");
            var closedInterceptor = ClientHintsRequests.ForCore(closingTab.CoreWebView2, () => true, null, stripClientHints: false);
            var pendingClose = closedInterceptor.HandleFailureAsync("", "invalid-closed-tab-fixture", null,
                new System.Runtime.InteropServices.COMException("fixture", unchecked((int)0x80070057)), BrowserProtocolOperation.ContinueRequest, false);
            Require(!pendingClose.IsCompleted, "native failRequest pending before real tab closure");
            await closingSession.CloseTabAsync(closingTab);
            await pendingClose;
            Require(lifecycle.GetState(profile.Id).Phase == LifecyclePhase.Open && Session().Views.Count == 1
                && notices.Count == 0 && !Directory.Exists(store.DirectoryPath), "real tab closure during error IPC preserves profile and emits no false crash report");
            Console.WriteLine("PASS: production closed-tab Fetch failure: real native failRequest pending at CloseTabAsync; remaining profile stays open, no crash report.");
            Require((await lifecycle.CloseAsync(profile.Id)).Outcome == CloseOutcome.Closed, "normal close");
            await Task.Delay(100);
            Require(notices.Count == 0 && !Directory.Exists(store.DirectoryPath), "normal close produces no crash report");
            await Open();
            var generation = Session().Context;
            for (var i = 1; i <= 2; i++)
            {
                var core = Session().Views[0].CoreWebView2;
                // Page.crash intentionally disconnects CDP; observe the task fault without waiting on a dead renderer.
                _ = core.CallDevToolsProtocolMethodAsync("Page.crash", "{}")
                    .ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                await WaitNotice(i, true);
                Require(lifecycle.GetState(profile.Id).Phase == LifecyclePhase.Open, "renderer crash keeps recoverable profile session");
                Require(notices[^1].Failure.Kind == ProfileCrashKind.RenderProcessExited && notices[^1].Context == generation,
                    "real renderer failure and generation captured");
                CloseDialogs(); core.Reload(); await Loaded(Session());
            }
            Require(await engine.OpenTabAsync(Session(), profile.TestStartUrl!) is not null, "second tab before browser crash");
            await KillBrowser(); await WaitNotice(3, true);
            Require(notices[^1].Failure.Kind == ProfileCrashKind.BrowserProcessExited, "browser exit classified");
            CloseDialogs(); await Open();
            Require(Session().Context != generation, "new generation after browser crash");
            Directory.Move(store.DirectoryPath, store.DirectoryPath + "-kept");
            await File.WriteAllTextAsync(store.DirectoryPath, "blocking-file");
            await KillBrowser(); await WaitNotice(4, false);
            Require(await File.ReadAllTextAsync(store.DirectoryPath) == "blocking-file", "report failure does not overwrite existing data");
            CloseDialogs(); File.Delete(store.DirectoryPath); Directory.Move(store.DirectoryPath + "-kept", store.DirectoryPath);
            await Open(); await KillBrowser(); await WaitNotice(5, true); CloseDialogs();
            await Open(); Require((await lifecycle.CloseAsync(profile.Id)).Outcome == CloseOutcome.Closed, "final normal close");
            await Task.Delay(100);
            Require(notices.Count == 5 && Directory.GetFiles(store.DirectoryPath, "*.json").Length == 4, "no duplicate browser-exit or normal-close report");
            await Open();
            var intercepted = ClientHintsRequests.ForCore(Session().Views[0].CoreWebView2, () => true, null, stripClientHints: false);
            var diagnostic = (Action<Exception>)typeof(ClientHintsRequests).GetField("_failureDiagnostic", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(intercepted)!;
            var stop = (Func<string, Task>)typeof(ClientHintsRequests).GetField("_onFailure", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(intercepted)!;
            var comFailure = new System.Runtime.InteropServices.COMException("Class not registered https://private.example.invalid/?token=private-token", unchecked((int)0x80040154));
            // Inject the same HRESULT into the installed production failure callbacks, without changing COM registration.
            diagnostic(comFailure);
            await stop("Не удалось ограничить HTTP Client Hints: Class not registered");
            await WaitNotice(6, true);
            Require(lifecycle.GetState(profile.Id).Phase == LifecyclePhase.Closed, "protection failure remains fail-closed");
            Require(notices[^1].Failure is { Kind: ProfileCrashKind.ProtectionFailed, Area: ProfileFailureArea.HttpClientHints, HResult: unchecked((int)0x80040154) },
                "Client Hints report preserves component and HRESULT");
            var controlledJson = await File.ReadAllTextAsync(notices[^1].ReportPath!);
            Require(!controlledJson.Contains("private.example.invalid", StringComparison.Ordinal), "COM error message excluded");
            CloseDialogs(); await Open();
            diagnostic(comFailure); await stop("stale protection callback");
            Require(lifecycle.GetState(profile.Id).Phase == LifecyclePhase.Open && notices.Count == 6, "old failure callback cannot stop reopened profile or duplicate report");
            await lifecycle.CloseAsync(profile.Id);
            repository.Update(profile with { BrowserTimeZoneAuto = true }); // No GeoIP database exists in this isolated fixture.
            Require((await lifecycle.OpenAsync(profile.Id)).Outcome == OpenOutcome.Failed, "technical startup failure before browser creation");
            await WaitNotice(7, true);
            Require(notices[^1].Failure.Kind == ProfileCrashKind.StartupFailed, "technical startup failure has report and window");
            CloseDialogs();
            repository.Update(profile);
            await Open();
            var genericFailure = ClientHintsRequests.ForCore(Session().Views[0].CoreWebView2, () => true, null, stripClientHints: false);
            var genericStop = (Func<string, Task>)typeof(ClientHintsRequests).GetField("_onFailure", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(genericFailure)!;
            await genericStop("privacy guard failure without managed exception");
            await WaitNotice(8, true);
            Require(notices[^1].Failure is { Kind: ProfileCrashKind.ProtectionFailed, Area: ProfileFailureArea.PrivacyProtection, HResult: null,
                PrivacyProtection.Trigger: PrivacyProtectionTrigger.ClientHintsFiltering }, "generic protection stop has report with trigger and without fabricated error code");
            CloseDialogs();
            foreach (var file in Directory.GetFiles(store.DirectoryPath, "*.json"))
            {
                var json = await File.ReadAllTextAsync(file); using var parsed = JsonDocument.Parse(json);
                foreach (var secret in new[] { profile.Id.ToString(), profile.DisplayName, "private@example.invalid", "private-token", "127.0.0.1", paths.Root })
                    Require(!json.Contains(secret, StringComparison.OrdinalIgnoreCase), "shareable report excludes private fixture data");
            }
            Console.WriteLine("PASS: profile crash reports: two real renderer crashes, multi-tab browser crash deduplicated, reopened generation reports again, normal close excluded, disk failure still cleans up and displays actionable dialog, throwing subscriber isolated, JSON privacy allowlist.");
            Console.WriteLine("PASS: controlled profile failure reports: injected Client Hints COM 0x80040154 reaches installed production reporting/stop callbacks, report and actionable window, fail-closed cleanup, no duplicate, stale callback ignored; real missing-database startup failure before browser creation and generic protection failure also report; exception message excluded. Original COM failure on user PC not reproduced.");
        }
        finally
        {
            CloseDialogs();
            foreach (var live in lifecycle.LiveProfiles()) await lifecycle.CloseAsync(live.ProfileId);
            shell.Close();
        }
    }

    private static IEnumerable<Button> Buttons(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Button button) yield return button;
            foreach (var descendant in Buttons(child)) yield return descendant;
        }
    }
    private static async Task Loaded(WebView2Session session)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try { if (await session.Views[0].CoreWebView2.ExecuteScriptAsync("document.readyState==='complete'&&document.title==='A18 fixture'") == "true") return; }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
            if (watch.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException("Crash fixture page recovery timed out.");
            await Task.Delay(30);
        }
    }
    private static async Task Until(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        { if (watch.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException("Crash report notification/cleanup timed out."); await Task.Delay(25); }
    }
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException("Profile crash report regression: " + message); }
}
