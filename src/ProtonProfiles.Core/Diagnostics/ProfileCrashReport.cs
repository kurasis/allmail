using System.Text.Json;
using System.Text.Json.Serialization;
using ProtonProfiles.Core.Model;
using ProtonProfiles.Core.Storage;

namespace ProtonProfiles.Core.Diagnostics;

public enum ProfileCrashKind
{
    BrowserProcessExited, RenderProcessExited, RenderProcessUnresponsive, FrameRenderProcessExited,
    UtilityProcessExited, SandboxHelperProcessExited, GpuProcessExited, PpapiPluginProcessExited,
    PpapiBrokerProcessExited, UnknownProcessExited,
}

public enum ProfileCrashReason
{
    Unknown, Unexpected, Unresponsive, Terminated, Crashed, LaunchFailed, OutOfMemory,
    ProfileDeleted, NormalExit, AbnormalExit, IntegrityFailure,
}

/// <summary>Only typed failure metadata; never native free-text descriptions, URLs or module paths.</summary>
public enum ProfileCrashSource { ProfileTab, PermissionGuard, BrowserEnvironment }

public sealed record ProfileCrashFailure(ProfileCrashKind Kind, ProfileCrashReason Reason, int? ExitCode,
    ProfileCrashSource Source = ProfileCrashSource.ProfileTab);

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

    public static string Summary(ProfileCrashFailure failure) => failure.Source == ProfileCrashSource.PermissionGuard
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
