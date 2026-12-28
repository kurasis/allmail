using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.IO;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProtonProfiles.Core.Diagnostics;
using ProtonProfiles.Core.Lifecycle;
using ProtonProfiles.Core.Model;
using ProtonProfiles.Core.Network;
using ProtonProfiles.Core.Privacy;
using ProtonProfiles.Core.Storage;

namespace ProtonProfiles.App.Browser;

/// <summary>One environment generation: live and deferred profile tabs, auxiliary windows and the retained exit signal.</summary>
public sealed class WebView2Session : IBrowserSession
{
    internal sealed class TabSlot(Guid id, string address, WebView2? view = null)
    {
        public Guid Id { get; } = id;
        public WebView2? View { get; set; } = view;
        public string Address { get; set; } = address;
        public bool Ready { get; set; }
        public bool ExcludeFromSave { get; set; }
        public Task<WebView2?>? Activation { get; set; }
        public bool IsDeferred => View is null;
    }

    private readonly CoreWebView2Environment _environment;
    private readonly IBrowserViewHost _host;
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<TabSlot> _tabs = [];
    private readonly Dictionary<WebView2, List<BrowserDownloadTracker>> _downloads = [];
    private readonly Dictionary<WebView2, BrowserDownloadIdentity> _downloadIdentities = [];
    private readonly Dictionary<WebView2, Dictionary<Guid, Task<string?>>> _downloadChoices = [];
    private readonly Dictionary<CoreWebView2, WebView2> _controllers = [];
    private readonly List<Window> _auxiliary = [];
    private Window? _permissionWindow;
    private Window? _downloadWindow;
    private readonly Grid _downloadPages = new();
    private readonly HashSet<WebView2> _backgroundViews = [];
    private readonly Dictionary<WebView2, int> _pendingDownloads = [];
    internal Func<Task<WebView2?>>? CreateEmptyTabAsync { get; set; }
    internal int BackgroundDownloadViewCount => _backgroundViews.Count;
    internal int DownloadIdentityCount => _downloadIdentities.Values.Sum(identity => identity.RememberedCount);
    internal int DownloadChoiceCount => _downloadChoices.Values.Sum(choices => choices.Count);
    private bool _closing;
    private int _lastTabCount;
    internal AuthenticatedProxyRelay? ProxyRelay { get; set; }
    internal BrowserTabsStore? TabsStore { get; set; }
    internal bool StartupCompleted { get; set; }
    internal Action<ProfileCrashFailure>? CrashDetected { get; set; }
    private bool _browserCrashReported;
    private bool _controlledFailureReported;
    internal bool TryBeginControlledFailureReport()
    {
        if (_controlledFailureReported) return false;
        _controlledFailureReported = true;
        return true;
    }
    private readonly System.Diagnostics.Stopwatch _uptime = System.Diagnostics.Stopwatch.StartNew();
    internal TimeSpan Uptime => _uptime.Elapsed;

    public GenerationContext Context { get; }
    public Task ProcessExited => _exited.Task;
    public int? BrowserProcessId { get; internal set; }
    public string? RuntimeVersion { get; internal set; }
    public string? FailureReason { get; internal set; }
    public WebView2? MainView => _host.ActiveView(Context);
    public IReadOnlyList<WebView2> Views => _tabs.Where(t => t.View is not null).Select(t => t.View!).ToArray();
    public int TabCount => _tabs.Count;
    internal int ReportTabCount => _tabs.Count > 0 ? _tabs.Count : _lastTabCount;
    public CoreWebView2BrowserProcessExitKind? ExitKind { get; private set; }

    /// <summary>Connections of every view of this generation, for the user's local diagnostics window.</summary>
    public ConnectionLog Connections { get; } = new();
    public ConnectionLogFile? LogFile { get; internal set; }

    internal CoreWebView2Environment Environment => _environment;
    internal CoreWebView2ControllerOptions? ControllerOptions { get; set; }
    internal BrowserStartRequest? Request { get; set; }
    internal ProfileConfig? Config { get; set; }
    internal GeoIpTimeZoneResolution? AutoTimeZone { get; set; }
    public bool IsClosing => _closing;
    public int WebRtcGuardRegistrations { get; internal set; }
    public bool WebRtcGuardFailed { get; internal set; }
    public WebRtcReadbackSummary WebRtcReadback { get; internal set; } = WebRtcReadbackSummary.Empty;
    public PageGuardReadbackSummary AudioReadback { get; internal set; } = PageGuardReadbackSummary.Empty;
    public int AudioGuardRegistrations { get; internal set; }
    public bool AudioGuardFailed { get; internal set; }

    /// <summary>Registration/readback in documents is not evidence of coverage in every Runtime context.</summary>
    public string WebRtcStatusText =>
        (Config?.WebRtcPagePolicy == WebRtcPagePolicy.Allow ? "WebRTC разрешён для совместимости. "
            : WebRtcGuardFailed ? "Проверка блокировки WebRTC не пройдена; профиль закрывается. "
            : $"Блокировка WebRTC зарегистрирована в {WebRtcGuardRegistrations} окнах; полное покрытие не проверено. ")
        + (WebRtcReadback.Unavailable > 0 ? "Некоторые документы не удалось проверить; это не подтверждает отсутствие утечек. " : string.Empty)
        + (Config?.WebRtcNetworkPolicy == WebRtcNetworkPolicy.RestrictNonProxiedUdpExperimental
            ? "Ограничение UDP вне прокси настроено экспериментально; сетевое действие не проверено. "
            : "Сетевые ограничения WebRTC не настроены. ")
        + (Config is not null && AudioPageGuard.IsEnabled(Config.GraphicsPolicy)
            ? AudioGuardFailed ? "Проверка блокировки Web Audio не пройдена. "
                : $"Блокировка Web Audio зарегистрирована в {AudioGuardRegistrations} окнах; полное покрытие не проверено. " : string.Empty)
        + "Независимая сетевая защита не установлена. Среда выполнения: " + (RuntimeVersion ?? "не определена");

    public WebView2Session(GenerationContext context, CoreWebView2Environment environment, IBrowserViewHost host)
    {
        Context = context;
        _environment = environment;
        _host = host;
        // Subscribed at creation so shutdown cannot race the subscription (spec §4.4).
        _environment.BrowserProcessExited += OnBrowserProcessExited;
    }

    private void OnBrowserProcessExited(object? sender, CoreWebView2BrowserProcessExitedEventArgs e)
    {
        ExitKind = e.BrowserProcessExitKind;
        _environment.BrowserProcessExited -= OnBrowserProcessExited;
        if (!_closing && ExitKind == CoreWebView2BrowserProcessExitKind.Failed)
            ReportCrash(new ProfileCrashFailure(ProfileCrashKind.BrowserProcessExited, ProfileCrashReason.Unexpected, null, ProfileCrashSource.BrowserEnvironment));
        _exited.TrySetResult();
    }

    private void ReportCrash(ProfileCrashFailure failure)
    {
        if (_closing || Request is { } request && !request.IsCurrentGeneration(Context)) return;
        if (failure.Kind == ProfileCrashKind.BrowserProcessExited)
        {
            if (_browserCrashReported) return;
            _browserCrashReported = true; // ProcessFailed on several tabs and BrowserProcessExited describe one incident.
        }
        if (failure.Kind == ProfileCrashKind.BrowserProcessExited || failure.Source == ProfileCrashSource.PermissionGuard || !StartupCompleted)
            _controlledFailureReported = true;
        CrashDetected?.Invoke(failure);
    }

    private void ReportCrash(CoreWebView2ProcessFailedEventArgs e, ProfileCrashSource source = ProfileCrashSource.ProfileTab) => ReportCrash(new ProfileCrashFailure(
        Enum.TryParse<ProfileCrashKind>(e.ProcessFailedKind.ToString(), out var kind) ? kind : ProfileCrashKind.UnknownProcessExited,
        Enum.TryParse<ProfileCrashReason>(e.Reason.ToString(), out var reason) ? reason : ProfileCrashReason.Unknown,
        e.ExitCode, e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited ? ProfileCrashSource.BrowserEnvironment : source));

    internal TabSlot? FindSlot(Guid tabId) => _tabs.FirstOrDefault(t => t.Id == tabId);
    internal TabSlot? FindSlot(WebView2 view) => _tabs.FirstOrDefault(t => ReferenceEquals(t.View, view));
    internal IReadOnlyList<Guid> TabIds => _tabs.Select(t => t.Id).ToArray();

    internal void SetMainView(Guid tabId, WebView2 view, string initialAddress)
    {
        _tabs.Add(new TabSlot(tabId, initialAddress, view));
        _lastTabCount = _tabs.Count;
    }

    /// <summary>Populates unloaded tabs before and after the already-started active tab in one batch.</summary>
    internal void RestoreDeferredTabs(BrowserTabsSnapshot snapshot, Guid activeTabId)
    {
        if (_closing || snapshot.Addresses.Length <= 1) return;
        var activeSlot = FindSlot(activeTabId);
        if (activeSlot is null) return;
        var activeIndex = Math.Clamp(snapshot.ActiveIndex, 0, snapshot.Addresses.Length - 1);
        var before = new List<(Guid Id, string Address)>(activeIndex);
        var after = new List<(Guid Id, string Address)>(snapshot.Addresses.Length - activeIndex - 1);
        var beforeSlots = new List<TabSlot>(activeIndex);
        var afterSlots = new List<TabSlot>(snapshot.Addresses.Length - activeIndex - 1);
        for (var i = 0; i < snapshot.Addresses.Length; i++)
        {
            if (i == activeIndex) continue;
            var slot = new TabSlot(Guid.NewGuid(), snapshot.Addresses[i]);
            if (i < activeIndex) { beforeSlots.Add(slot); before.Add((slot.Id, slot.Address)); }
            else { afterSlots.Add(slot); after.Add((slot.Id, slot.Address)); }
        }
        var currentActivePosition = _tabs.IndexOf(activeSlot);
        if (beforeSlots.Count > 0) _tabs.InsertRange(currentActivePosition, beforeSlots);
        if (afterSlots.Count > 0) _tabs.InsertRange(_tabs.IndexOf(activeSlot) + 1, afterSlots);
        _lastTabCount = _tabs.Count;
        _host.AttachDeferred(Context, before, after);
    }

    internal void RegisterController(WebView2 view)
    {
        var core = view.CoreWebView2;
        _controllers.Add(core, view);
        core.ProcessFailed += (_, e) =>
        {
            if (_controllers.ContainsKey(core)) ReportCrash(e); // Includes retained background-download controllers.
        };
        core.SourceChanged += (_, _) => RememberAddress(view, core.Source);
        core.NavigationStarting += (_, e) => { if (!e.Cancel) RememberAddress(view, e.Uri); };
    }

    private void RememberAddress(WebView2 view, string? address)
    {
        if (_closing || address is null || FindSlot(view) is not { Ready: true } slot) return;
        if (BrowserTabsSnapshot.Create([address], 0).Addresses is [var normalized]) slot.Address = normalized;
    }

    internal WebView2? FindView(CoreWebView2 core) => _controllers.GetValueOrDefault(core);
    internal bool ContainsView(WebView2 view) => FindSlot(view) is not null;
    internal bool OwnsDownloadView(WebView2 view) => ContainsView(view) || _backgroundViews.Contains(view);

    internal bool OpenDownloadDetails(Guid? downloadId = null)
    {
        if (_closing || MainView is not { IsVisible: true } active || !ContainsView(active)) return false;
        // Recent downloads can be scoped to their controller, even within one profile.
        // Opening another tab's hub can show an empty list while this transfer exists.
        var view = downloadId is null ? active : _downloads.FirstOrDefault(pair => pair.Value.Any(d => d.DownloadId == downloadId)).Key;
        if (view?.CoreWebView2 is not { } core || !OwnsDownloadView(view)) return false;
        if (_backgroundViews.Contains(view))
        {
            if (_downloadWindow is null) return false;
            foreach (WebView2 page in _downloadPages.Children) page.Visibility = ReferenceEquals(page, view) ? Visibility.Visible : Visibility.Hidden;
            _downloadWindow.Title = "Подробности фоновой загрузки — SecureBrowser";
            _downloadWindow.WindowStyle = WindowStyle.SingleBorderWindow;
            _downloadWindow.Width = 480; _downloadWindow.Height = 420;
            var owner = Window.GetWindow(active);
            if (owner is not null) _downloadWindow.Owner = owner;
            _downloadWindow.Left = owner is null ? 100 : owner.Left + Math.Max(0, (owner.ActualWidth - 480) / 2);
            _downloadWindow.Top = owner is null ? 100 : owner.Top + Math.Max(0, (owner.ActualHeight - 420) / 2);
            _downloadWindow.Opacity = 1;
            _downloadWindow.Activate();
        }
        else if (FindSlot(view) is { } slot) _host.SelectTab(Context, slot.Id);
        core.OpenDefaultDownloadDialog();
        return true;
    }

    private bool HasDownloads(WebView2 view) => _pendingDownloads.GetValueOrDefault(view) > 0
        || _downloads.TryGetValue(view, out var downloads) && downloads.Count > 0;
    internal void BeginDownload(WebView2 view) => _pendingDownloads[view] = _pendingDownloads.GetValueOrDefault(view) + 1;
    internal void EndDownload(WebView2 view)
    {
        if (_pendingDownloads.GetValueOrDefault(view) <= 1) _pendingDownloads.Remove(view);
        else _pendingDownloads[view]--;
        TrimDownloadBookkeeping(view);
        ReleaseDownloadViewLater(view);
    }

    private void TrimDownloadBookkeeping(WebView2 view)
    {
        // A duplicate native retry may still be awaiting the same save choice.
        // Keep its identity until all DownloadStarting deferrals have returned.
        if (_pendingDownloads.GetValueOrDefault(view) > 0) return;
        bool Active(Guid id) => FindResumingDownload(view, id) is not null;
        if (_downloadChoices.TryGetValue(view, out var choices))
            foreach (var id in choices.Keys.Where(id => !Active(id)).ToArray()) choices.Remove(id);
        if (_downloadIdentities.TryGetValue(view, out var identity)) identity.RetainActive(Active);
    }

    private void ReleaseDownloadViewLater(WebView2 view)
    {
        // Native completion callbacks/deferrals must return before disposing their controller.
        _ = view.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_backgroundViews.Contains(view) && !HasDownloads(view)) DisposeView(view);
        }), DispatcherPriority.Background);
    }

    internal void TabReady(WebView2 view)
    {
        if (_closing || FindSlot(view) is not { } slot) return;
        slot.Ready = true;
        if (slot.Address == "about:blank") RememberAddress(view, view.CoreWebView2.Source);
        _host.TabReady(Context, view);
    }

    /// <summary>
    /// Browser.setPermission is owned by its DevTools session; closing that session clears all overrides for
    /// its BrowserContext. Keep one private controller alive until every user/diagnostic tab has closed.
    /// </summary>
    internal async Task InitializePermissionGuardAsync(ProfileConfig config, Action<string>? diagnostic)
    {
        if (!AdditionalFingerprintPrivacy.IsEnabled(config.GraphicsPolicy) || _permissionWindow is not null || _closing) return;
        var view = new WebView2();
        var window = new Window { Title = "SecureBrowser", Width = 1, Height = 1, Left = -10000, Top = -10000,
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = view, WindowStyle = WindowStyle.None };
        _permissionWindow = window;
        async Task StopAfterGuardLossAsync()
        {
            if (!_closing && Request is { } request && request.IsCurrentGeneration(Context))
            {
                FailureReason = "Контроллер защиты разрешений закрыт; профиль остановлен.";
                if (TryBeginControlledFailureReport())
                    ReportCrash(ProfileCrashFailure.Protection(ProfileFailureArea.PermissionGuard));
                await CloseAsync();
                await _host.StopProfileAsync(Context, FailureReason);
            }
        }
        window.Closed += (_, _) =>
        {
            view.Dispose();
            if (ReferenceEquals(_permissionWindow, window)) _permissionWindow = null;
            if (!_closing) window.Dispatcher.BeginInvoke(new Action(async () => await StopAfterGuardLossAsync()));
        };
        window.Show();
        await view.EnsureCoreWebView2Async(_environment, ControllerOptions);
        if (_closing) return;
        var core = view.CoreWebView2;
        WebView2Engine.ConfigureReputationChecking(core, config);
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.NavigationStarting += (_, e) => e.Cancel = e.Uri != "about:blank";
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => { e.Handled = true; e.SavesInProfile = false; e.State = CoreWebView2PermissionState.Deny; };
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.ProcessFailed += (_, e) =>
        {
            ReportCrash(e, ProfileCrashSource.PermissionGuard);
            if (!_closing) window.Dispatcher.BeginInvoke(new Action(async () => await StopAfterGuardLossAsync()));
        };
        await RefreshHardwarePermissionsAsync(config, diagnostic);
    }

    internal Task RefreshHardwarePermissionsAsync(ProfileConfig config, Action<string>? diagnostic)
    {
        if (!AdditionalFingerprintPrivacy.IsEnabled(config.GraphicsPolicy)) return Task.CompletedTask;
        if (_closing || _permissionWindow?.Content is not WebView2 { CoreWebView2: { } core })
            throw new InvalidOperationException("Контроллер защиты разрешений недоступен; открытие заблокировано.");
        return BrowserHardwarePermissions.ApplyAsync(core, config, diagnostic);
    }

    /// <summary>Creates an unnavigated child or binds one to a deferred tab in the same environment and profile (S18).</summary>
    internal async Task<WebView2?> CreateTabViewAsync(CoreWebView2ControllerOptions controllerOptions, Guid? existingTabId = null, string initialAddress = "about:blank")
    {
        if (_closing) return null;
        var view = new WebView2 { Visibility = Visibility.Hidden };
        TabSlot slot;
        if (existingTabId is { } deferredId)
        {
            var found = FindSlot(deferredId);
            if (found is null || found.View is not null) { view.Dispose(); return null; }
            slot = found;
            slot.View = view;
            _host.BindDeferred(Context, slot.Id, view);
        }
        else
        {
            slot = new TabSlot(Guid.NewGuid(), initialAddress, view);
            _tabs.Add(slot);
            _lastTabCount = _tabs.Count;
            _host.Attach(Context, slot.Id, view);
        }
        try { await view.EnsureCoreWebView2Async(_environment, controllerOptions); }
        catch { RemoveView(view); throw; }
        if (_closing || !ContainsView(view)) { RemoveView(view); return null; }
        try
        {
            WebView2Engine.ConfigureReputationChecking(view.CoreWebView2, Config ?? throw new InvalidOperationException("Настройки профиля недоступны."));
            BrowserWindowCloseHandling.UseTabOwnership(view);
            RegisterController(view);
        }
        catch { RemoveView(view); throw; }
        return view;
    }

    internal void RegisterDownload(WebView2 view, BrowserDownloadTracker tracker)
    {
        if (!_downloads.TryGetValue(view, out var downloads)) _downloads[view] = downloads = [];
        downloads.Add(tracker);
        tracker.Stopped += () =>
        {
            downloads.Remove(tracker);
            TrimDownloadBookkeeping(view);
            ReleaseDownloadViewLater(view);
        };
    }

    internal async Task InitializeDownloadsAsync(CoreWebView2 core)
    {
        var view = _controllers[core];
        var identity = new BrowserDownloadIdentity(core);
        try { await identity.EnableAsync(); }
        catch { identity.Dispose(); throw; }
        if (_closing || !ContainsView(view)) { identity.Dispose(); return; }
        _downloadIdentities.Add(view, identity);
    }

    internal BrowserDownloadTracker? FindResumingDownload(WebView2 view, Guid? id) =>
        id is not null && _downloads.TryGetValue(view, out var downloads) ? downloads.LastOrDefault(d => d.DownloadId == id) : null;
    internal long? CompletedDownloadBytes(WebView2 view, Guid? id) => id is not null && _downloadIdentities.TryGetValue(view, out var identity)
        ? identity.CompletedBytes(id.Value) : null;
    internal Task<Guid?> IdentifyDownloadAsync(WebView2 view, string uri) => _downloadIdentities.TryGetValue(view, out var identity)
        ? identity.TakeAsync(uri, id => FindResumingDownload(view, id) is not null || _downloadChoices.TryGetValue(view, out var choices) && choices.ContainsKey(id)) : Task.FromResult<Guid?>(null);

    internal Task<string?> ChooseDownloadPathAsync(WebView2 view, Guid? id, Func<Task<string?>> choose)
    {
        if (id is null) return choose();
        if (!_downloadChoices.TryGetValue(view, out var choices)) _downloadChoices[view] = choices = [];
        if (choices.TryGetValue(id.Value, out var pending)) return pending;
        var result = new TaskCompletionSource<string?>(); choices[id.Value] = result.Task;
        async Task Resolve() { try { result.TrySetResult(await choose()); } catch (Exception e) { result.TrySetException(e); } }
        _ = Resolve(); return result.Task;
    }

    internal void DownloadStarted(WebView2 view) => RememberAddress(view, view.CoreWebView2.Source);

    internal void RemoveView(WebView2 view)
    {
        var slot = FindSlot(view);
        if (slot is null)
        {
            DisposeView(view);
            return;
        }
        _tabs.Remove(slot);
        if (!_closing && HasDownloads(view))
        {
            // The native download belongs to this profile, even after its tab disappears.
            _backgroundViews.Add(view);
            _host.Detach(Context, slot.Id, view);
            if (_downloadWindow is null)
            {
                _downloadWindow = new Window { Title = "SecureBrowser", Width = 1, Height = 1,
                    Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
                    Opacity = 0, WindowStyle = WindowStyle.None, Content = _downloadPages };
                _downloadWindow.Closing += (_, e) =>
                {
                    // Dismissing review must not destroy a retained download controller.
                    if (_closing || _backgroundViews.Count == 0) return;
                    e.Cancel = true;
                    foreach (WebView2 page in _downloadPages.Children)
                    {
                        try { page.CoreWebView2?.CloseDefaultDownloadDialog(); }
                        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
                        page.Visibility = Visibility.Hidden;
                    }
                    _downloadWindow!.Opacity = 0;
                    _downloadWindow.Width = 1; _downloadWindow.Height = 1;
                    _downloadWindow.Left = -10000; _downloadWindow.Top = -10000;
                    _downloadWindow.WindowStyle = WindowStyle.None;
                };
                _downloadWindow.Show();
            }
            view.Visibility = Visibility.Hidden;
            _downloadPages.Children.Add(view);
            return;
        }
        DisposeView(view);
        _host.Detach(Context, slot.Id, view);
    }

    private void RemoveSlot(TabSlot slot)
    {
        if (slot.View is { } view) { RemoveView(view); return; }
        if (!_tabs.Remove(slot)) return;
        _host.Detach(Context, slot.Id, null);
    }

    private void DisposeView(WebView2 view)
    {
        _backgroundViews.Remove(view);
        _pendingDownloads.Remove(view);
        if (_downloadIdentities.Remove(view, out var identity)) identity.Dispose();
        _downloadChoices.Remove(view);
        if (_downloads.Remove(view, out var downloads))
            foreach (var download in downloads.ToArray()) download.Close("Профиль закрыт.");
        foreach (var core in _controllers.Where(pair => ReferenceEquals(pair.Value, view)).Select(pair => pair.Key).ToArray())
        {
            ClientHintsRequests.Release(core);
            _controllers.Remove(core);
        }
        view.Dispose();
        _downloadPages.Children.Remove(view);
        if (_backgroundViews.Count == 0 && _downloadWindow is { } window)
        {
            _downloadWindow = null;
            window.Content = null;
            window.Close();
        }
    }

    public bool MoveTab(Guid tabId, int index)
    {
        if (_closing || index < 0 || index >= _tabs.Count) return false;
        var oldIndex = _tabs.FindIndex(t => t.Id == tabId);
        if (oldIndex < 0) return false;
        var slot = _tabs[oldIndex];
        if (!slot.Ready && !slot.IsDeferred) return false;
        _tabs.RemoveAt(oldIndex);
        _tabs.Insert(index, slot);
        return true;
    }

    public Task CloseTabAsync(WebView2 view) => FindSlot(view) is { } slot ? CloseTabAsync(slot.Id) : Task.CompletedTask;

    public async Task CloseTabAsync(Guid tabId)
    {
        if (_closing || FindSlot(tabId) is not { } slot) return;
        if (_tabs.Count == 1 && Views.Concat(_backgroundViews).Any(HasDownloads))
        {
            // Keep the profile, proxy and downloads alive when the last visible tab closes.
            if (CreateEmptyTabAsync is null || await CreateEmptyTabAsync() is null) return;
            if (_closing || !_tabs.Contains(slot)) return;
            RemoveSlot(slot);
        }
        else if (_tabs.Count == 1)
        {
            // Explicitly closing the last tab must not resurrect it on the next profile launch.
            slot.ExcludeFromSave = true;
            await _host.StopProfileAsync(Context, "Закрыта последняя вкладка профиля.");
        }
        else RemoveSlot(slot);
    }

    /// <summary>A window holding extra controllers of this environment (diagnostics); closed before the environment shuts down.</summary>
    internal void RegisterAuxiliaryWindow(Window window)
    {
        _auxiliary.Add(window);
        window.Closed += (_, _) => _auxiliary.Remove(window);
    }

    /// <summary>Closes children and controllers and disposes the WPF controls. Exit is awaited by the lifecycle service.</summary>
    public Task CloseAsync()
    {
        if (_closing) return Task.CompletedTask;
        _closing = true;
        _lastTabCount = _tabs.Count;
        if (StartupCompleted && TabsStore is not null)
        {
            var saveable = _tabs.Where(t => !t.ExcludeFromSave && (t.Ready || t.IsDeferred)).ToArray();
            var activeId = _host.ActiveTabId(Context);
            var activeIndex = activeId is { } id ? Array.FindIndex(saveable, t => t.Id == id) : 0;
            if (activeIndex < 0) activeIndex = 0;
            try { TabsStore.Save(Context.ProfileId, BrowserTabsSnapshot.Create(saveable.Select(t => t.Address), activeIndex)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { _host.ReportProblem(Context, "Не удалось сохранить вкладки; предыдущий список сохранён: " + e.Message); }
        }
        foreach (var w in _auxiliary.ToList())
        {
            try { w.Close(); } catch (InvalidOperationException) { }
        }
        _auxiliary.Clear();
        try { LogFile?.Dispose(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { _host.ReportProblem(Context, "Не удалось завершить запись журнала соединений: " + e.Message); }
        LogFile = null;
        foreach (var slot in _tabs.ToArray()) RemoveSlot(slot);
        foreach (var view in _backgroundViews.ToArray()) DisposeView(view);
        if (_permissionWindow is { } permissionWindow)
        {
            _permissionWindow = null;
            if (permissionWindow.Content is WebView2 guard) guard.Dispose();
            permissionWindow.Content = null;
            permissionWindow.Close();
        }
        ProxyRelay?.Dispose();
        ProxyRelay = null;
        return Task.CompletedTask;
    }
}
