using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ProtonProfiles.Core.Lifecycle;
using ProtonProfiles.Core.Navigation;
using System.Windows.Automation;

namespace ProtonProfiles.App.Browser;

/// <summary>One profile's tab strip and address bar. Hidden live tabs retain their pages; deferred tabs load on selection.</summary>
public sealed class ProfileBrowserTabs : UserControl
{
    private sealed class Tab(Guid id, WebView2? view, string? deferredAddress, Button select, Button close, TextBlock title)
    {
        public Guid Id { get; } = id;
        public WebView2? View { get; set; } = view;
        public string? DeferredAddress { get; set; } = deferredAddress;
        public string? PendingNavigateAddress { get; set; }
        public Button Select { get; } = select;
        public Button Close { get; } = close;
        public TextBlock Title { get; } = title;
        public Border Header { get; set; } = null!;
        public bool Ready { get; set; }
        public bool Loading { get; set; }
        public bool Activating { get; set; }
        public bool IsDeferred => View is null;
        public bool CanInteract => Ready || IsDeferred;
        public string DragToken { get; } = Guid.NewGuid().ToString("N");
    }

    private readonly List<Tab> _tabs = [];
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal };
    private readonly Grid _pages = new();
    private readonly ScrollViewer _tabScroll;
    // OLE transports a string, avoiding serialization of browser controls or private managed objects.
    private const string TabDragFormat = "AllMails.ProfileTab.v1";
    private readonly string _dragScope = Guid.NewGuid().ToString("N");
    private Tab? _dragCandidate;
    private Point _dragStart;
    private readonly TextBox _address = new() { Margin = new Thickness(6, 0, 6, 0), MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center, MinWidth = 100 };
    private readonly TextBlock _status = new() { Foreground = new SolidColorBrush(Color.FromRgb(91, 91, 102)), FontSize = 11, Margin = new Thickness(12, 3, 12, 3) };
    private readonly Button _back;
    private readonly Button _forward;
    private readonly Button _reload;
    private readonly Button _add;
    private Tab? _active;
    private bool _editingAddress;

    public GenerationContext Context { get; }
    public string HomeAddress { get; set; }
    // Selecting/saving a tab must also work after its native browser has crashed.
    // Reading CoreWebView2 here would throw before the owner can dispose that control.
    public WebView2? ActiveView => _active is { Ready: true, View: { } view } ? view : null;
    public Guid? ActiveTabId => _active?.Id;
    public int Count => _tabs.Count;
    public event Action? NewTabRequested;
    public event Action<Guid>? CloseTabRequested;
    public event Func<Guid, int, bool>? TabMoveRequested;
    public event Func<Guid, Task<WebView2?>>? ActivateTabRequested;

    public ProfileBrowserTabs(GenerationContext context, string homeAddress)
    {
        Context = context;
        HomeAddress = homeAddress;
        var statusStyle = new Style(typeof(TextBlock));
        var emptyStatus = new Trigger { Property = TextBlock.TextProperty, Value = string.Empty };
        emptyStatus.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        statusStyle.Triggers.Add(emptyStatus);
        _status.Style = statusStyle;
        var root = new DockPanel();
        var tabsBar = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(240, 240, 244)) };
        _add = MakeButton("+", "Новая вкладка (Ctrl+T)", () => { NewTabRequested?.Invoke(); FocusAddress(); });
        _add.Margin = new Thickness(6, 4, 2, 4);
        _add.Width = 34;
        _add.FontSize = 20;
        _add.VerticalAlignment = VerticalAlignment.Center;
        _strip.Children.Add(_add);
        _tabScroll = new ScrollViewer { Content = _strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        tabsBar.Children.Add(_tabScroll);
        _strip.AllowDrop = true;
        _strip.DragOver += (_, e) => HandleTabDrop(e, _tabs.Count, false);
        _strip.Drop += (_, e) => HandleTabDrop(e, _tabs.Count, true);
        _tabScroll.AllowDrop = true;
        _tabScroll.DragOver += (_, e) => HandleTabDrop(e, _tabs.Count, false);
        _tabScroll.Drop += (_, e) => HandleTabDrop(e, _tabs.Count, true);
        _tabScroll.PreviewDragOver += (_, e) =>
        {
            if (DraggedTab(e.Data) is null) return;
            var x = e.GetPosition(_tabScroll).X;
            if (x < 24) _tabScroll.ScrollToHorizontalOffset(_tabScroll.HorizontalOffset - 20);
            else if (x > _tabScroll.ActualWidth - 24) _tabScroll.ScrollToHorizontalOffset(_tabScroll.HorizontalOffset + 20);
        };
        var tabChrome = new Border { Child = tabsBar, Background = tabsBar.Background, Padding = new Thickness(6, 5, 6, 3) };
        DockPanel.SetDock(tabChrome, Dock.Top);
        root.Children.Add(tabChrome);
        var navigation = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        _back = MakeButton("←", "Назад (Alt+←)", () => { if (ActiveView?.CoreWebView2 is { CanGoBack: true } core) core.GoBack(); });
        _forward = MakeButton("→", "Вперёд (Alt+→)", () => { if (ActiveView?.CoreWebView2 is { CanGoForward: true } core) core.GoForward(); });
        _reload = MakeButton("↻", "Обновить / остановить (F5)", ReloadOrStop);
        buttons.Children.Add(_back);
        buttons.Children.Add(_forward);
        buttons.Children.Add(_reload);
        buttons.Children.Add(MakeButton("⌂", "Сайт профиля", () => Navigate(HomeAddress)));
        DockPanel.SetDock(buttons, Dock.Left);
        navigation.Children.Add(buttons);
        var go = MakeButton("Перейти", "Открыть введённый адрес", () => Navigate(_address.Text));
        DockPanel.SetDock(go, Dock.Right);
        navigation.Children.Add(go);
        _address.SetValue(AutomationProperties.NameProperty, "Адрес сайта");
        _address.ToolTip = "HTTP/HTTPS адрес (Ctrl+L). Адрес без схемы открывается через HTTPS.";
        _address.GotKeyboardFocus += (_, _) => { _editingAddress = true; _address.SelectAll(); };
        _address.LostKeyboardFocus += (_, _) => { _editingAddress = false; Refresh(); };
        _address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Navigate(_address.Text); }
            else if (e.Key == Key.Escape) { _editingAddress = false; Refresh(); ActiveView?.Focus(); e.Handled = true; }
        };
        navigation.Children.Add(_address);
        var navigationChrome = new Border { Child = navigation, Padding = new Thickness(8, 6, 8, 8), Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(220, 220, 229)), BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(navigationChrome, Dock.Top);
        root.Children.Add(navigationChrome);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);
        root.Children.Add(_pages);
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            var action = Shortcut(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
            if (action is null) return;
            e.Handled = true;
            // WebView2 forwards accelerator keys to WPF; return from its callback before browser commands.
            Dispatcher.BeginInvoke(new Action(() => Execute(action)));
        };
        Refresh();
    }

    private Button MakeButton(string text, string tooltip, Action action)
    {
        var button = new Button { Content = text, ToolTip = tooltip, Margin = new Thickness(2), Padding = new Thickness(8, 4, 8, 4) };
        if (TryFindResource("ToolbarButton") is Style style) button.Style = style;
        if (text.Length == 1) { button.Width = 34; button.FontSize = 18; }
        button.SetValue(AutomationProperties.NameProperty, tooltip);
        button.Click += (_, _) => Execute(action);
        return button;
    }

    private void Execute(Action action)
    {
        try { action(); }
        catch (Exception e) { _status.Text = "Не удалось выполнить действие: " + e.Message; }
    }

    private static string DeferredTitle(string address)
    {
        if (address == "about:blank") return "Новая вкладка";
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
        {
            var path = uri.AbsolutePath.Trim('/');
            return string.IsNullOrEmpty(path) ? uri.IdnHost : $"{uri.IdnHost}/{path}";
        }
        return address;
    }

    private Tab CreateTab(Guid id, WebView2? view, string? deferredAddress)
    {
        var title = new TextBlock
        {
            Text = deferredAddress is not null ? DeferredTitle(deferredAddress) : "Подготовка…",
            Width = 160,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var select = MakeButton("", deferredAddress ?? "Выбрать вкладку", () => Select(id));
        var menu = new ContextMenu();
        var left = new MenuItem { Header = "Переместить вкладку влево", InputGestureText = "Ctrl+Shift+PgUp" };
        var right = new MenuItem { Header = "Переместить вкладку вправо", InputGestureText = "Ctrl+Shift+PgDn" };
        left.Click += (_, _) => Execute(() => MoveTab(id, -1));
        right.Click += (_, _) => Execute(() => MoveTab(id, 1));
        menu.Items.Add(left); menu.Items.Add(right); select.ContextMenu = menu;
        menu.Opened += (_, _) => { var index = _tabs.FindIndex(t => t.Id == id);
            left.IsEnabled = index > 0; right.IsEnabled = index >= 0 && index < _tabs.Count - 1; };
        select.Content = title;
        select.Margin = new Thickness(0);
        select.BorderThickness = new Thickness(0);
        select.Background = Brushes.Transparent;
        var close = MakeButton("×", "Закрыть вкладку (Ctrl+W)", () => RequestClose(id));
        close.Margin = new Thickness(0);
        close.Padding = new Thickness(4);
        close.Width = 28;
        close.FontSize = 17;
        close.BorderThickness = new Thickness(0);
        close.Background = Brushes.Transparent;
        close.IsEnabled = view is null;
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(select);
        Grid.SetColumn(close, 1);
        content.Children.Add(close);
        var header = new Border
        {
            Child = content, Margin = new Thickness(2, 4, 2, 4), BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(8),
            ClipToBounds = true
        };
        var tab = new Tab(id, view, deferredAddress, select, close, title) { Header = header };
        header.PreviewMouseDown += (_, e) =>
        {
            _dragCandidate = null;
            if (e.ChangedButton == MouseButton.Left && tab.CanInteract && !IsInside(e.OriginalSource as DependencyObject, close))
            {
                _dragCandidate = tab;
                _dragStart = e.GetPosition(_strip);
            }
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            // Return from the mouse callback before disposing a browser controller.
            Dispatcher.BeginInvoke(new Action(() => Execute(() => RequestClose(id))));
        };
        header.PreviewMouseUp += (_, _) => _dragCandidate = null;
        header.PreviewMouseMove += (_, e) =>
        {
            if (_dragCandidate != tab || e.LeftButton != MouseButtonState.Pressed) return;
            var delta = e.GetPosition(_strip) - _dragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragCandidate = null;
            e.Handled = true;
            select.ReleaseMouseCapture();
            Execute(() => DragDrop.DoDragDrop(header, CreateTabDragData(id), DragDropEffects.Move));
        };
        header.AllowDrop = true;
        header.DragOver += (_, e) => HandleTabDrop(e, _tabs.IndexOf(tab) + (e.GetPosition(header).X >= header.ActualWidth / 2 ? 1 : 0), false);
        header.Drop += (_, e) => HandleTabDrop(e, _tabs.IndexOf(tab) + (e.GetPosition(header).X >= header.ActualWidth / 2 ? 1 : 0), true);
        return tab;
    }

    private void HookView(Tab tab, WebView2 view)
    {
        tab.View = view;
        _pages.Children.Add(view);
        view.Visibility = Visibility.Hidden;
        view.CoreWebView2InitializationCompleted += (_, e) =>
        {
            if (!e.IsSuccess || !_tabs.Contains(tab) || !ReferenceEquals(tab.View, view)) return;
            var core = view.CoreWebView2;
            core.SourceChanged += (_, _) => RefreshIfPresent(tab);
            core.DocumentTitleChanged += (_, _) => RefreshIfPresent(tab);
            core.HistoryChanged += (_, _) => RefreshIfPresent(tab);
            core.NavigationStarting += (_, _) => { tab.Loading = true; _status.Text = string.Empty; RefreshIfPresent(tab); };
            core.NavigationCompleted += (_, ready) =>
            {
                if (!_tabs.Contains(tab) || !ReferenceEquals(tab.View, view)) return;
                tab.Loading = false;
                if (ReferenceEquals(tab, _active)) _status.Text = ready.IsSuccess || ready.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled
                    ? string.Empty : "Не удалось загрузить страницу: " + ready.WebErrorStatus;
                Refresh();
            };
        };
    }

    public void Add(Guid id, WebView2 view)
    {
        var tab = CreateTab(id, view, deferredAddress: null);
        _tabs.Add(tab);
        // The add button is the final item, immediately after the last tab, in the same scrollable row.
        _strip.Children.Insert(_strip.Children.Count - 1, tab.Header);
        HookView(tab, view);
        SelectTab(tab);
    }

    /// <summary>Inserts deferred (unloaded) tabs around the current active tab in one layout/refresh pass.</summary>
    public void AddDeferred(IReadOnlyList<(Guid Id, string Address)> before, IReadOnlyList<(Guid Id, string Address)> after)
    {
        var activeIndex = _active is not null ? _tabs.IndexOf(_active) : 0;
        if (activeIndex < 0) activeIndex = 0;
        for (var i = 0; i < before.Count; i++)
        {
            var tab = CreateTab(before[i].Id, view: null, deferredAddress: before[i].Address);
            var insertAt = activeIndex + i;
            _tabs.Insert(insertAt, tab);
            _strip.Children.Insert(insertAt, tab.Header);
        }
        var afterBase = activeIndex + before.Count + (_tabs.Count > before.Count ? 1 : 0);
        for (var i = 0; i < after.Count; i++)
        {
            var tab = CreateTab(after[i].Id, view: null, deferredAddress: after[i].Address);
            var insertAt = Math.Min(afterBase + i, _tabs.Count);
            _tabs.Insert(insertAt, tab);
            _strip.Children.Insert(insertAt, tab.Header);
        }
        Refresh();
        _active?.Header.BringIntoView();
    }

    /// <summary>Binds a live WebView2 control to an existing deferred tab without disturbing tab order.</summary>
    public void BindView(Guid id, WebView2 view)
    {
        var tab = _tabs.FirstOrDefault(t => t.Id == id);
        if (tab is null) return;
        tab.Activating = true;
        HookView(tab, view);
        Refresh();
    }

    private static bool IsInside(DependencyObject? source, DependencyObject target)
    {
        for (var current = source; current is not null; current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (ReferenceEquals(current, target)) return true;
        return false;
    }

    internal DataObject CreateTabDragData(WebView2 view) => new(TabDragFormat,
        _tabs.FirstOrDefault(t => ReferenceEquals(t.View, view)) is { } tab ? _dragScope + "/" + tab.DragToken : string.Empty, false);

    internal DataObject CreateTabDragData(Guid id) => new(TabDragFormat,
        _tabs.FirstOrDefault(t => t.Id == id) is { } tab ? _dragScope + "/" + tab.DragToken : string.Empty, false);

    private Tab? DraggedTab(IDataObject data) => data.GetDataPresent(TabDragFormat, false) && data.GetData(TabDragFormat, false) is string token
        ? _tabs.FirstOrDefault(t => t.CanInteract && token == _dragScope + "/" + t.DragToken) : null;

    private void HandleTabDrop(DragEventArgs e, int insertionIndex, bool drop)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (!e.AllowedEffects.HasFlag(DragDropEffects.Move) || DraggedTab(e.Data) is not { } tab) return;
        e.Effects = DragDropEffects.Move;
        if (!drop) return;
        var oldIndex = _tabs.IndexOf(tab);
        var index = Math.Clamp(insertionIndex > oldIndex ? insertionIndex - 1 : insertionIndex, 0, _tabs.Count - 1);
        if (index == oldIndex) return;
        if (TabMoveRequested?.Invoke(tab.Id, index) != true) { e.Effects = DragDropEffects.None; return; }
        Reorder(tab, oldIndex, index);
    }

    private void MoveTab(Guid id, int direction)
    {
        var oldIndex = _tabs.FindIndex(t => t.Id == id && t.CanInteract);
        var index = oldIndex + direction;
        if (oldIndex < 0 || index < 0 || index >= _tabs.Count) return;
        var tab = _tabs[oldIndex];
        if (TabMoveRequested?.Invoke(id, index) != true) return;
        Reorder(tab, oldIndex, index);
    }

    private void Reorder(Tab tab, int oldIndex, int index)
    {
        _tabs.RemoveAt(oldIndex);
        _tabs.Insert(index, tab);
        _strip.Children.Remove(tab.Header);
        _strip.Children.Insert(index, tab.Header);
        tab.Header.BringIntoView();
        Refresh();
        // Keep the selected controller and live/deferred state unchanged; only the strip and saved ordering move.
    }

    public void MarkReady(WebView2 view)
    {
        var tab = _tabs.FirstOrDefault(t => ReferenceEquals(t.View, view));
        if (tab is null) return;
        var wasActivating = tab.Activating;
        tab.Ready = true;
        tab.Activating = false;
        tab.Close.IsEnabled = true;
        if (!wasActivating && tab.PendingNavigateAddress is { } pending)
        {
            tab.PendingNavigateAddress = null;
            try { view.CoreWebView2?.Navigate(pending); }
            catch (Exception e) { _status.Text = "Не удалось открыть адрес: " + e.Message; }
        }
        Refresh();
    }

    public void Remove(Guid id)
    {
        var index = _tabs.FindIndex(t => t.Id == id);
        if (index < 0) return;
        var tab = _tabs[index];
        if (ReferenceEquals(_dragCandidate, tab)) _dragCandidate = null;
        _tabs.RemoveAt(index);
        _strip.Children.Remove(tab.Header);
        if (tab.View is { } view) _pages.Children.Remove(view);
        var selectionChanged = ReferenceEquals(tab, _active);
        if (selectionChanged) _active = _tabs.Count == 0 ? null : _tabs[Math.Min(index, _tabs.Count - 1)];
        _editingAddress = false;
        _status.Text = string.Empty;
        Refresh();
        if (selectionChanged && _active is { IsDeferred: true, Activating: false } next) TriggerActivation(next);
    }

    public void Select(Guid id) => SelectTab(_tabs.FirstOrDefault(t => t.Id == id));
    public void Select(WebView2 view) => SelectTab(_tabs.FirstOrDefault(t => ReferenceEquals(t.View, view)));

    private void SelectTab(Tab? tab)
    {
        _active = tab;
        _editingAddress = false;
        _status.Text = string.Empty;
        Refresh();
        _active?.Header.BringIntoView();
        if (_active is not null && ReferenceEquals(_active, _tabs.LastOrDefault())) _add.BringIntoView();
        if (_active is { IsDeferred: true, Activating: false } deferred) TriggerActivation(deferred);
    }

    private void TriggerActivation(Tab tab)
    {
        tab.Activating = true;
        tab.Title.Text = "Подготовка…";
        Refresh();
        _ = ActivateDeferredAsync(tab);
    }

    private async Task ActivateDeferredAsync(Tab tab)
    {
        try
        {
            var activated = ActivateTabRequested is { } handler ? await handler(tab.Id) : null;
            if (activated is not null && _tabs.Contains(tab) && tab.Ready && tab.PendingNavigateAddress is { } pending)
            {
                tab.PendingNavigateAddress = null;
                activated.CoreWebView2?.Navigate(pending);
            }
        }
        catch (Exception e)
        {
            if (_tabs.Contains(tab) && ReferenceEquals(tab, _active))
                _status.Text = "Не удалось открыть вкладку: " + e.Message;
        }
        finally
        {
            if (_tabs.Contains(tab) && tab.IsDeferred)
            {
                tab.Activating = false;
                Refresh();
            }
        }
    }

    public void FocusAddress() { _address.Focus(); _address.SelectAll(); }
    private void RefreshIfPresent(Tab tab) { if (_tabs.Contains(tab)) Refresh(); }

    private void Refresh()
    {
        foreach (var tab in _tabs)
        {
            var selected = ReferenceEquals(tab, _active);
            if (tab.View is { } view) view.Visibility = selected && tab.Ready ? Visibility.Visible : Visibility.Hidden;
            tab.Select.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            tab.Header.Background = selected ? Brushes.White : Brushes.Transparent;
            tab.Header.BorderBrush = selected ? new SolidColorBrush(Color.FromRgb(220, 220, 229)) : Brushes.Transparent;
            try
            {
                if (tab.Ready && tab.View?.CoreWebView2 is { } core)
                {
                    var text = string.IsNullOrWhiteSpace(core.DocumentTitle) ? (core.Source == "about:blank" ? "Новая вкладка" : core.Source) : core.DocumentTitle;
                    tab.Title.Text = (tab.Loading ? "… " : string.Empty) + text;
                    tab.Select.ToolTip = core.Source;
                }
                else if (tab.IsDeferred)
                {
                    tab.Title.Text = tab.Activating ? "Подготовка…" : DeferredTitle(tab.DeferredAddress ?? "about:blank");
                    tab.Select.ToolTip = tab.DeferredAddress ?? "about:blank";
                }
            }
            catch (Exception error) when (error is InvalidOperationException or COMException)
            { tab.Ready = false; tab.Loading = false; tab.Title.Text = "Браузер недоступен"; }
            var deferredSuffix = tab.IsDeferred && !tab.Activating ? ", не загружена" : "";
            AutomationProperties.SetName(tab.Select, $"Вкладка: {tab.Title.Text}" + (selected ? ", выбрана" : "") + deferredSuffix);
            AutomationProperties.SetItemStatus(tab.Select, selected ? "Выбрана" : (tab.IsDeferred ? "Отложена" : "Не выбрана"));
            AutomationProperties.SetName(tab.Close, $"Закрыть вкладку: {tab.Title.Text}");
        }
        try
        {
            var active = _active?.Ready == true ? ActiveView?.CoreWebView2 : null;
            _back.IsEnabled = active?.CanGoBack == true;
            _forward.IsEnabled = active?.CanGoForward == true;
            _reload.IsEnabled = active is not null || _active is { IsDeferred: true };
            _reload.Content = _active?.Loading == true ? "×" : "↻";
            if (!_editingAddress)
            {
                var displayed = active is not null ? active.Source : _active?.PendingNavigateAddress ?? _active?.DeferredAddress;
                _address.Text = string.IsNullOrEmpty(displayed) || displayed == "about:blank" ? string.Empty : displayed;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or COMException)
        { _back.IsEnabled = _forward.IsEnabled = _reload.IsEnabled = false; }
    }

    private void Navigate(string address)
    {
        if (!BrowserAddress.TryNormalize(address, out var normalized)) { _status.Text = "Введите HTTP/HTTPS адрес сайта."; return; }
        if (ActiveView?.CoreWebView2 is { } core)
        {
            try { _editingAddress = false; _status.Text = string.Empty; core.Navigate(normalized); ActiveView?.Focus(); }
            catch (Exception e) { _status.Text = "Не удалось открыть адрес: " + e.Message; }
            return;
        }
        if (_active is { } active)
        {
            _editingAddress = false;
            _status.Text = string.Empty;
            active.DeferredAddress = normalized;
            active.PendingNavigateAddress = normalized;
            if (active.IsDeferred && !active.Activating) TriggerActivation(active);
            else Refresh();
            return;
        }
        _status.Text = "Вкладка ещё подготавливается.";
    }

    private void ReloadOrStop()
    {
        if (_active is { IsDeferred: true, Activating: false } deferred) { TriggerActivation(deferred); return; }
        if (ActiveView?.CoreWebView2 is not { } core) return;
        if (_active?.Loading == true) core.Stop(); else core.Reload();
    }

    private void RequestClose(Guid id)
    {
        if (_tabs.Any(t => t.Id == id && t.CanInteract)) CloseTabRequested?.Invoke(id);
    }

    private Action? Shortcut(Key key, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Control)
            return key switch
            {
                Key.T => () => { NewTabRequested?.Invoke(); FocusAddress(); },
                Key.W => () => { if (_active is { CanInteract: true } active) RequestClose(active.Id); },
                Key.L => FocusAddress,
                Key.Tab => () => Cycle(1),
                Key.R => ReloadOrStop,
                _ => null,
            };
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Tab) return () => Cycle(-1);
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key is Key.PageUp or Key.PageDown)
            return () => { if (_active is not null) MoveTab(_active.Id, key == Key.PageUp ? -1 : 1); };
        if (modifiers == ModifierKeys.Alt && key == Key.Left) return () => _back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (modifiers == ModifierKeys.Alt && key == Key.Right) return () => _forward.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return modifiers == ModifierKeys.None && key == Key.F5 ? ReloadOrStop : null;
    }

    private void Cycle(int direction)
    {
        if (_active is null || _tabs.Count < 2) return;
        SelectTab(_tabs[(_tabs.IndexOf(_active) + direction + _tabs.Count) % _tabs.Count]);
    }
}
