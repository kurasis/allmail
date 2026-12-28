using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProtonProfiles.App.Controls;
using ProtonProfiles.Core.Diagnostics;
using ProtonProfiles.App.Browser;

namespace ProtonProfiles.App.Dialogs;

/// <summary>Modeless: native cleanup and profile recovery continue while the report is visible.</summary>
public sealed class ProfileCrashWindow : Window
{
    public ProfileCrashWindow(Window owner, string? profileName, ProfileCrashNotification notification)
    {
        var connectionFailure = notification.Failure.Kind == ProfileCrashKind.ConnectionFailed;
        var geoIpResolutionFailure = notification.Failure.Kind == ProfileCrashKind.StartupFailed && notification.Failure.GeoIpResolution is not null;
        var heading = connectionFailure ? "Ошибка соединения"
            : geoIpResolutionFailure ? "Ошибка определения часового пояса"
            : "Сбой профиля";
        Title = heading + " — SecureBrowser";
        Owner = owner;
        Width = Math.Min(580, SystemParameters.WorkArea.Width - 40);
        MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 40);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = heading, FontSize = 20, FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrWhiteSpace(profileName))
            root.Children.Add(new TextBlock { Text = profileName, TextWrapping = TextWrapping.Wrap, MaxHeight = 50, TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(new TextBlock { Text = ProfileCrashReport.Summary(notification.Failure), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) });
        if (!connectionFailure && !geoIpResolutionFailure)
            root.Children.Add(new TextBlock { Text = $"Тип: {notification.Failure.Kind}; причина: {notification.Failure.Reason}; код: {notification.Failure.ExitCode?.ToString() ?? "не указан"}.", TextWrapping = TextWrapping.Wrap });
        if (geoIpResolutionFailure)
            root.Children.Add(new TextBlock { Text = $"Причина GeoIP: {notification.Failure.GeoIpResolution!.Reason}.", TextWrapping = TextWrapping.Wrap });
        else if (notification.Failure.Kind is ProfileCrashKind.ProtectionFailed or ProfileCrashKind.StartupFailed)
        {
            var detail = notification.Failure.PrivacyProtection is { } privacy
                ? $"Компонент: {notification.Failure.Area}; источник: {privacy.Trigger} ({privacy.Scope}/{privacy.Step}); HRESULT: {notification.Failure.HResultHex ?? "не указан"}."
                : $"Компонент: {notification.Failure.Area}; HRESULT: {notification.Failure.HResultHex ?? "не указан"}.";
            root.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap });
        }
        if (notification.Failure.HResult == unchecked((int)0x80040154))
            root.Children.Add(new TextBlock { Text = "WebView2 вернул Class not registered — ошибку регистрации COM. Пришлите отчёт; обновление или восстановление WebView2 Runtime может помочь.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        var status = new TextBlock { Text = notification.SaveError ?? "Отчёт сохранён локально. Пришлите JSON-файл для разбора ошибки. Пароли, адреса сайтов и содержимое страниц в него не включены; автоматической отправки нет.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) };
        root.Children.Add(status);
        if (notification.ReportPath is { } path)
        {
            var location = new TextBox { Text = path, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            root.Children.Add(UiAccessibility.LabelFor("Файл отчёта", location));
            root.Children.Add(location);
        }
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var open = new Button { Content = "Открыть отчёт", IsEnabled = notification.ReportPath is not null, IsDefault = true };
        var folder = new Button { Content = "Показать в папке", IsEnabled = notification.ReportPath is not null };
        void Launch(bool inFolder)
        {
            try
            {
                var path = notification.ReportPath!;
                if (!File.Exists(path))
                {
                    status.Text = "Файл отчёта перемещён или удалён.";
                    UiAccessibility.Announce(status, status.Text);
                    return;
                }
                var executable = inFolder
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
                var start = new ProcessStartInfo(executable) { UseShellExecute = false };
                if (inFolder) start.ArgumentList.Add("/select,");
                start.ArgumentList.Add(path);
                using var process = Process.Start(start);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
            { status.Text = "Не удалось открыть файл. Скопируйте путь к отчёту из поля выше."; UiAccessibility.Announce(status, status.Text); }
        }
        open.Click += (_, _) => Launch(false);
        folder.Click += (_, _) => Launch(true);
        var close = new Button { Content = "Закрыть" };
        close.Click += (_, _) => Close();
        foreach (var button in new[] { open, folder, close })
        { button.Margin = new Thickness(6, 4, 0, 0); buttons.Children.Add(button); }
        root.Children.Add(buttons);
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Loaded += (_, _) => { if (open.IsEnabled) open.Focus(); else close.Focus(); };
    }
}
