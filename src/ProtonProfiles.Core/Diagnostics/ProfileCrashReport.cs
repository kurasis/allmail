using System.Text.Json;
using System.Text.Json.Serialization;
using ProtonProfiles.Core.Model;
using ProtonProfiles.Core.Storage;

namespace ProtonProfiles.Core.Diagnostics;

public enum ProfileCrashKind
{
    BrowserProcessExited, RenderProcessExited, RenderProcessUnresponsive, FrameRenderProcessExited,
    UtilityProcessExited, SandboxHelperProcessExited, GpuProcessExited, PpapiPluginProcessExited,
    PpapiBrokerProcessExited, UnknownProcessExited, ProtectionFailed, StartupFailed, ConnectionFailed,
}

public enum ProfileCrashReason
{
    Unknown, Unexpected, Unresponsive, Terminated, Crashed, LaunchFailed, OutOfMemory,
    ProfileDeleted, NormalExit, AbnormalExit, IntegrityFailure, ConnectionUnavailable,
}

/// <summary>Only typed failure metadata; never native free-text descriptions, URLs or module paths.</summary>
public enum ProfileCrashSource { ProfileTab, PermissionGuard, BrowserEnvironment, ProfileProtection }

public enum ProfileFailureArea { BrowserProcess, ProfileStartup, PrivacyProtection, HttpClientHints, PermissionGuard }

public sealed record ProfileCrashFailure(ProfileCrashKind Kind, ProfileCrashReason Reason, int? ExitCode,
    ProfileCrashSource Source = ProfileCrashSource.ProfileTab,
    ProfileFailureArea Area = ProfileFailureArea.BrowserProcess, int? HResult = null)
{
    public string[]? ManagedFrames { get; init; }
    public BrowserProtocolFailure? Protocol { get; init; }
    public PrivacyProtectionFailure? PrivacyProtection { get; init; }
    public GeoIpDiscoveryFailure? GeoIpDiscovery { get; init; }
    public GeoIpResolutionFailure? GeoIpResolution { get; init; }
    public ProxyConnectionFailure? ProxyConnection { get; init; }
    public ProxyRelayFailure? ObservedProxyRelayFailure { get; init; }
    public string? HResultHex => HResult is { } code ? $"0x{code:X8}" : null;
    public static ProfileCrashFailure Protection(ProfileFailureArea area, Exception? error = null,
        PrivacyProtectionFailure? privacy = null) => new(
        ProfileCrashKind.ProtectionFailed, ProfileCrashReason.Unexpected, null,
        ProfileCrashSource.ProfileProtection, area, error?.HResult)
        { ManagedFrames = TechnicalFrames(error), Protocol = (error as BrowserProtocolException)?.Failure, PrivacyProtection = privacy };
    public static ProfileCrashFailure Startup(Exception error)
    {
        var geoIp = error as GeoIpDiscoveryException;
        var geoIpResolution = error as GeoIpResolutionException;
        var proxy = error as ProxyConnectionException;
        var connection = proxy is not null || geoIp is not null && geoIp.Failure.Reason != GeoIpDiscoveryReason.EvaluationFailed;
        return new(
            connection ? ProfileCrashKind.ConnectionFailed : ProfileCrashKind.StartupFailed,
            connection ? ProfileCrashReason.ConnectionUnavailable : ProfileCrashReason.LaunchFailed, null,
            ProfileCrashSource.BrowserEnvironment, ProfileFailureArea.ProfileStartup, error.HResult)
        {
            ManagedFrames = TechnicalFrames(error), GeoIpDiscovery = geoIp?.Failure, GeoIpResolution = geoIpResolution?.Failure,
            ProxyConnection = proxy?.Failure, ObservedProxyRelayFailure = proxy?.ObservedRelayFailure ?? geoIp?.ObservedRelayFailure,
        };
    }

    // Only application/SDK method symbols. Never raw StackTrace strings, file paths, line numbers or argument values.
    private static string[]? TechnicalFrames(Exception? error) => error is null ? null
        : new System.Diagnostics.StackTrace(error is BrowserProtocolException protocol ? protocol.InnerException! : error, false).GetFrames().Select(frame => frame.GetMethod())
            .Where(method => method?.DeclaringType?.Namespace is { } ns
                && (ns.StartsWith("Microsoft.Web.WebView2.", StringComparison.Ordinal)
                    || ns.StartsWith("ProtonProfiles.App.Browser", StringComparison.Ordinal)
                    || ns.StartsWith("ProtonProfiles.Core.Privacy", StringComparison.Ordinal)))
            .Select(method => $"{method!.DeclaringType!.FullName}.{method.Name}")
            .Take(12).ToArray();
}

/// <summary>An allowlist snapshot, deliberately independent of profile identity, exception text and connection logs.</summary>
public sealed record ProfileCrashReport(
    DateTimeOffset OccurredAtUtc, EnvironmentInfo Environment, ProfileCrashFailure Failure,
    TimeSpan SessionUptime, bool StartupCompleted, int OpenTabs,
    GraphicsPolicy GraphicsPolicy, PrivacyException PrivacyExceptions, NetworkMode NetworkMode,
    WebRtcPagePolicy WebRtcPagePolicy, WebRtcNetworkPolicy WebRtcNetworkPolicy, bool ReputationCheckingEnabled)
{
    public int SchemaVersion => 1;
    public string Excluded => "Имена и UUID профилей, URL, IP и адреса прокси, пути, пароли, токены, cookie, заголовки, содержимое страниц, сетевые журналы и дампы памяти не включены. Автоматической отправки нет.";

    public static ProfileCrashReport Capture(EnvironmentInfo environment, ProfileCrashFailure failure,
        ProfileConfig config, TimeSpan uptime, bool startupCompleted, int openTabs) => new(
        DateTimeOffset.UtcNow, environment, failure, uptime, startupCompleted, openTabs,
        config.GraphicsPolicy, config.PrivacyExceptions, config.NetworkMode,
        config.WebRtcPagePolicy, config.WebRtcNetworkPolicy, config.ReputationCheckingEnabled);

    public static string Summary(ProfileCrashFailure failure) => failure.Kind switch
    {
        ProfileCrashKind.ConnectionFailed => (failure.ObservedProxyRelayFailure is not null || failure.ProxyConnection is not null
            ? ProxyConnectionMessages.Describe(failure.ObservedProxyRelayFailure)
            : "Не удалось определить IP для автоматического часового пояса. Проверьте соединение, прокси и доступность сервисов определения IP.")
            + " После устранения причины откройте профиль снова.",
        ProfileCrashKind.StartupFailed when failure.GeoIpResolution is { } resolution =>
            GeoIpResolutionMessages.Describe(resolution.Reason),
        ProfileCrashKind.ProtectionFailed when failure.Area == ProfileFailureArea.HttpClientHints =>
            "Не удалось применить защиту HTTP Client Hints. Профиль закрыт. Перезапустите приложение; если ошибка повторяется, пришлите отчёт.",
        ProfileCrashKind.ProtectionFailed when failure.PrivacyProtection is { TimedOut: true } =>
            "Не удалось вовремя подтвердить защиту вложенного контекста браузера. Профиль закрыт. Откройте его заново; если ошибка повторяется, пришлите отчёт.",
        ProfileCrashKind.ProtectionFailed => "Не удалось подтвердить защиту профиля. Профиль закрыт. Откройте его заново; если ошибка повторяется, пришлите отчёт.",
        ProfileCrashKind.StartupFailed => "Не удалось запустить профиль. Проверьте настройки и WebView2 Runtime; если ошибка повторяется, пришлите отчёт.",
        _ => ProcessSummary(failure),
    };

    private static string ProcessSummary(ProfileCrashFailure failure) => failure.Source == ProfileCrashSource.PermissionGuard
        && failure.Kind != ProfileCrashKind.BrowserProcessExited
        ? "Процесс контроллера защиты завершился с ошибкой. Откройте профиль заново."
        : failure.Kind switch
    {
        ProfileCrashKind.BrowserProcessExited => "Процесс браузера профиля неожиданно завершился. Откройте профиль заново.",
        ProfileCrashKind.RenderProcessUnresponsive => "Страница профиля не отвечает. Подождите или перезагрузите вкладку.",
        ProfileCrashKind.RenderProcessExited or ProfileCrashKind.FrameRenderProcessExited => "Процесс страницы профиля завершился с ошибкой. Перезагрузите вкладку.",
        _ => "Вспомогательный процесс браузера завершился с ошибкой. Если сайт не работает, откройте профиль заново.",
    };
}

/// <summary>Local reports survive profile deletion/reset. A failed write never exposes a partial JSON as a report.</summary>
public sealed class ProfileCrashReportStore(ManagedPaths paths)
{
    public string DirectoryPath => Path.Combine(paths.LogsRoot, "CrashReports");
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<string> SaveAsync(ProfileCrashReport report)
    {
        Directory.CreateDirectory(DirectoryPath);
        var file = Path.Combine(DirectoryPath, $"SecureBrowser-crash-{report.OccurredAtUtc:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        var temporary = file + ".tmp";
        var created = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous))
            {
                created = true;
                await JsonSerializer.SerializeAsync(stream, report, Json);
            }
            File.Move(temporary, file);
            return file;
        }
        finally
        {
            try { if (created) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
