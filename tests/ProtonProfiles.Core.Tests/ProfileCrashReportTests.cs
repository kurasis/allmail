using System.Text.Json;
using ProtonProfiles.Core.Diagnostics;
using ProtonProfiles.Core.Model;
using ProtonProfiles.Core.Storage;

namespace ProtonProfiles.Core.Tests;

public sealed class ProfileCrashReportTests : IDisposable
{
    private readonly ManagedPaths _paths = new(Path.Combine(Path.GetTempPath(), "crash-reports-" + Guid.NewGuid().ToString("N")));
    private static readonly EnvironmentInfo Environment = new("0.1.64", "Core", "1.0.4258.31", "154.0.1.2", "Windows 11", ".NET 10", "X64");

    [Fact]
    public async Task Report_uses_allowlist_and_preserves_failure_evidence_without_profile_data()
    {
        var id = Guid.NewGuid();
        var profile = new ProfileConfig
        {
            Id = id, DisplayName = "private-label", EmailLabel = "private@example.invalid",
            TestStartUrl = "https://private.example.invalid/account?token=private-token",
            CustomUserAgent = "private-user-agent", BrowserTimeZoneId = "private-time-zone",
            Proxy = new(null, ProxyAuthMode.Basic, "private-credential-reference"),
            GraphicsPolicy = GraphicsPolicy.StrictFingerprintExperimental,
            PrivacyExceptions = PrivacyException.CanvasTextMetrics,
        };
        var failure = new ProfileCrashFailure(ProfileCrashKind.RenderProcessExited, ProfileCrashReason.OutOfMemory, -1073741819);
        var report = ProfileCrashReport.Capture(Environment, failure, profile, TimeSpan.FromMinutes(3), true, 2);
        var store = new ProfileCrashReportStore(_paths);
        var file = await store.SaveAsync(report);
        var json = await File.ReadAllTextAsync(file);
        foreach (var secret in new[] { id.ToString(), "private-label", "private@example.invalid", "private.example.invalid", "private-token", "private-user-agent", "private-time-zone", "private-credential-reference", _paths.Root })
            Assert.DoesNotContain(secret, json, StringComparison.OrdinalIgnoreCase);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(1, parsed.RootElement.GetProperty("SchemaVersion").GetInt32());
        var captured = parsed.RootElement.GetProperty("Failure");
        Assert.Equal("RenderProcessExited", captured.GetProperty("Kind").GetString());
        Assert.Equal("OutOfMemory", captured.GetProperty("Reason").GetString());
        Assert.Equal(-1073741819, captured.GetProperty("ExitCode").GetInt32());
        Assert.Equal(2, parsed.RootElement.GetProperty("OpenTabs").GetInt32());
        Assert.Equal("CanvasTextMetrics", parsed.RootElement.GetProperty("PrivacyExceptions").GetString());
        Assert.StartsWith(store.DirectoryPath + Path.DirectorySeparatorChar, file, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Protocol_failure_exports_operation_and_booleans_with_original_hresult_without_request_data()
    {
        var native = new System.Runtime.InteropServices.COMException("private-url?token=private-token", unchecked((int)0x80070057));
        Exception error = new BrowserProtocolException(native, new(BrowserProtocolOperation.ContinueRequest, false, true, false, false)
        { BlockRequestHResult = unchecked((int)0x80070057), CollectorView = true });
        var failure = ProfileCrashFailure.Protection(ProfileFailureArea.HttpClientHints, error);
        var file = await new ProfileCrashReportStore(_paths).SaveAsync(Report() with { Failure = failure });
        var json = await File.ReadAllTextAsync(file);
        Assert.DoesNotContain("private", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private", error.ToString(), StringComparison.OrdinalIgnoreCase);
        using var parsed = JsonDocument.Parse(json);
        var details = parsed.RootElement.GetProperty("Failure");
        Assert.Equal("0x80070057", details.GetProperty("HResultHex").GetString());
        Assert.Equal("ContinueRequest", details.GetProperty("Protocol").GetProperty("Operation").GetString());
        Assert.False(details.GetProperty("Protocol").GetProperty("HeadersChanged").GetBoolean());
        Assert.True(details.GetProperty("Protocol").GetProperty("HasNetworkId").GetBoolean());
        Assert.Equal("0x80070057", details.GetProperty("Protocol").GetProperty("BlockRequestHResultHex").GetString());
        Assert.True(details.GetProperty("Protocol").GetProperty("CollectorView").GetBoolean());
    }

    [Fact]
    public async Task Protection_and_startup_reports_keep_hresult_and_component_but_not_exception_text()
    {
        var error = new System.Runtime.InteropServices.COMException(
            "Class not registered https://private.example.invalid/?token=private-token C:\\Users\\private-user\\data private@example.invalid",
            unchecked((int)0x80040154));
        foreach (var failure in new[] { ProfileCrashFailure.Protection(ProfileFailureArea.HttpClientHints, error), ProfileCrashFailure.Startup(error) })
        {
            var file = await new ProfileCrashReportStore(_paths).SaveAsync(Report() with { Failure = failure });
            var json = await File.ReadAllTextAsync(file);
            Assert.DoesNotContain("private", json, StringComparison.OrdinalIgnoreCase);
            using var parsed = JsonDocument.Parse(json);
            var captured = parsed.RootElement.GetProperty("Failure");
            Assert.Equal(unchecked((int)0x80040154), captured.GetProperty("HResult").GetInt32());
            Assert.Equal("0x80040154", captured.GetProperty("HResultHex").GetString());
            Assert.Equal(failure.Area.ToString(), captured.GetProperty("Area").GetString());
            Assert.NotEmpty(ProfileCrashReport.Summary(failure));
        }
    }

    [Fact]
    public async Task Concurrent_crashes_keep_separate_complete_reports_and_no_temporary_files()
    {
        var store = new ProfileCrashReportStore(_paths);
        var files = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => store.SaveAsync(Report())));
        Assert.Equal(20, files.Distinct().Count());
        Assert.Equal(20, Directory.GetFiles(store.DirectoryPath).Length);
        foreach (var file in files) { using var json = JsonDocument.Parse(await File.ReadAllTextAsync(file)); }
        // Reset/deletion of a profile directory cannot remove independent crash evidence.
        var profileDirectory = _paths.ProfileDirectory(Guid.NewGuid());
        Directory.CreateDirectory(profileDirectory); Directory.Delete(profileDirectory, true);
        Assert.All(files, file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public async Task Unwritable_destination_leaves_existing_data_untouched_and_can_be_retried()
    {
        var store = new ProfileCrashReportStore(_paths);
        Directory.CreateDirectory(_paths.LogsRoot);
        await File.WriteAllTextAsync(store.DirectoryPath, "existing-data"); // A file blocks the directory, also under root in Linux CI.
        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(Report()));
        Assert.Equal("existing-data", await File.ReadAllTextAsync(store.DirectoryPath));
        File.Delete(store.DirectoryPath);
        Assert.True(File.Exists(await store.SaveAsync(Report())));
        Assert.Empty(Directory.GetFiles(store.DirectoryPath, "*.tmp"));
    }

    private static ProfileCrashReport Report() => ProfileCrashReport.Capture(Environment,
        new(ProfileCrashKind.BrowserProcessExited, ProfileCrashReason.Unexpected, null),
        new ProfileConfig { Id = Guid.NewGuid(), DisplayName = "not-exported" }, TimeSpan.FromSeconds(4), true, 1);

    public void Dispose() { if (Directory.Exists(_paths.Root)) Directory.Delete(_paths.Root, true); }
}
