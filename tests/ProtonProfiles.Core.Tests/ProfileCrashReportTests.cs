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
    public async Task Geoip_startup_report_keeps_typed_statuses_without_response_or_proxy_data()
    {
        var details = new GeoIpDiscoveryFailure(GeoIpDiscoveryReason.NoAddress, 2,
            GeoIpEndpointStatus.HttpError, GeoIpEndpointStatus.NetworkError, 503)
            { Ipv6NetworkError = GeoIpDiscoveryFailure.ClassifyNetworkError("https://private.invalid/?token=secret"), Ipv6CorsFailure = true };
        var failure = ProfileCrashFailure.Startup(new GeoIpDiscoveryException(details));
        Assert.Equal(ProfileCrashKind.ConnectionFailed, failure.Kind);
        var file = await new ProfileCrashReportStore(_paths).SaveAsync(Report() with { Failure = failure });
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(file));
        var captured = json.RootElement.GetProperty("Failure").GetProperty("GeoIpDiscovery");
        Assert.Equal("NoAddress", captured.GetProperty("Reason").GetString());
        Assert.Equal(2, captured.GetProperty("Attempts").GetInt32());
        Assert.Equal("HttpError", captured.GetProperty("Ipv4Status").GetString());
        Assert.Equal("NetworkError", captured.GetProperty("Ipv6Status").GetString());
        Assert.Equal(503, captured.GetProperty("Ipv4HttpStatus").GetInt32());
        Assert.Equal(JsonValueKind.Null, captured.GetProperty("Ipv6HttpStatus").ValueKind);
        // Only these closed categories/numbers can be exported; the API accepts no URL/body/error text.
        Assert.Equal("Unknown", captured.GetProperty("Ipv6NetworkError").GetString());
        Assert.True(captured.GetProperty("Ipv6CorsFailure").GetBoolean());
        Assert.Equal(12, captured.EnumerateObject().Count());
        Assert.Null(ProfileCrashFailure.Startup(new IOException("https://private.invalid/?token=secret")).GeoIpDiscovery);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(407)]
    [InlineData(429)]
    public async Task Proxy_refusal_is_a_connection_error_with_actionable_text_and_allowlisted_report(int status)
    {
        var error = new ProxyConnectionException(new(0, 0, false, new(true, null, GeoIpNetworkError.TunnelConnectionFailed, false)),
            new(ProxyRelayStage.Tunnel, status));
        var failure = ProfileCrashFailure.Startup(error);
        Assert.Equal(ProfileCrashKind.ConnectionFailed, failure.Kind);
        Assert.Equal(ProfileCrashReason.ConnectionUnavailable, failure.Reason);
        var summary = ProfileCrashReport.Summary(failure);
        Assert.Contains("HTTP " + status, summary);
        Assert.Contains("трафика", summary);
        Assert.DoesNotContain("WebView2", summary);
        var file = await new ProfileCrashReportStore(_paths).SaveAsync(Report() with { Failure = failure });
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(file));
        var captured = json.RootElement.GetProperty("Failure");
        Assert.Equal(status, captured.GetProperty("ObservedProxyRelayFailure").GetProperty("HttpStatus").GetInt32());
        Assert.Equal("ConnectionFailed", captured.GetProperty("Kind").GetString());
        Assert.False(captured.GetProperty("ProxyConnection").GetProperty("NavigationSucceeded").GetBoolean());
    }

    [Theory]
    [InlineData("net::ERR_PROXY_CONNECTION_FAILED", GeoIpNetworkError.ProxyConnectionFailed)]
    [InlineData("net::ERR_INVALID_AUTH_CREDENTIALS", GeoIpNetworkError.ProxyAuthenticationFailed)]
    [InlineData("net::ERR_TUNNEL_CONNECTION_FAILED", GeoIpNetworkError.TunnelConnectionFailed)]
    [InlineData("net::ERR_CERT_AUTHORITY_INVALID", GeoIpNetworkError.CertificateError)]
    [InlineData("net::ERR_NAME_NOT_RESOLVED", GeoIpNetworkError.DnsFailed)]
    [InlineData("net::ERR_CONNECTION_RESET", GeoIpNetworkError.ConnectionReset)]
    [InlineData(null, GeoIpNetworkError.Unknown)]
    [InlineData("net::ERR_FAILED https://private.invalid/?token=secret", GeoIpNetworkError.Unknown)]
    public void Geoip_network_error_is_an_allowlisted_category(string? text, GeoIpNetworkError expected) =>
        Assert.Equal(expected, GeoIpDiscoveryFailure.ClassifyNetworkError(text));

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

    [Fact]
    public async Task Privacy_protection_failure_exports_typed_trigger_scope_step_and_hresult_without_secrets()
    {
        var error = new TimeoutException("https://private.example.invalid/?token=private-token timed out");
        var failure = ProfileCrashFailure.Protection(ProfileFailureArea.PrivacyProtection, error,
            new(PrivacyProtectionTrigger.TargetAutoAttach, PrivacyTargetScope.ServiceWorker, PrivacyProtocolStep.ServiceWorkerResumeBatch, TimedOut: true));
        var file = await new ProfileCrashReportStore(_paths).SaveAsync(Report() with { Failure = failure });
        var json = await File.ReadAllTextAsync(file);
        Assert.DoesNotContain("private", json, StringComparison.OrdinalIgnoreCase);
        using var parsed = JsonDocument.Parse(json);
        var captured = parsed.RootElement.GetProperty("Failure");
        Assert.Equal("0x80131505", captured.GetProperty("HResultHex").GetString());
        var privacy = captured.GetProperty("PrivacyProtection");
        Assert.Equal("TargetAutoAttach", privacy.GetProperty("Trigger").GetString());
        Assert.Equal("ServiceWorker", privacy.GetProperty("Scope").GetString());
        Assert.Equal("ServiceWorkerResumeBatch", privacy.GetProperty("Step").GetString());
        Assert.True(privacy.GetProperty("TimedOut").GetBoolean());
        Assert.Contains("вовремя", ProfileCrashReport.Summary(failure));
    }

    [Theory]
    [InlineData(GeoIpResolutionReason.NoPublicAddress)]
    [InlineData(GeoIpResolutionReason.MissingIpv6Database)]
    [InlineData(GeoIpResolutionReason.TimeZoneNotFound)]
    [InlineData(GeoIpResolutionReason.AmbiguousCoordinates)]
    [InlineData(GeoIpResolutionReason.ConflictingAddressFamilies)]
    public async Task Geoip_resolution_failure_exports_reason_and_actionable_summary_without_runtime_blame(GeoIpResolutionReason reason)
    {
        var failure = ProfileCrashFailure.Startup(new GeoIpResolutionException(new(reason, true, true, true)));
        Assert.Equal(ProfileCrashKind.StartupFailed, failure.Kind);
        var summary = ProfileCrashReport.Summary(failure);
        Assert.NotEmpty(summary);
        Assert.DoesNotContain("WebView2", summary);
        var file = await new ProfileCrashReportStore(_paths).SaveAsync(Report() with { Failure = failure });
        var json = await File.ReadAllTextAsync(file);
        using var parsed = JsonDocument.Parse(json);
        var resolution = parsed.RootElement.GetProperty("Failure").GetProperty("GeoIpResolution");
        Assert.Equal(reason.ToString(), resolution.GetProperty("Reason").GetString());
        Assert.True(resolution.GetProperty("HasIpv4").GetBoolean());
        Assert.True(resolution.GetProperty("HasIpv6").GetBoolean());
        Assert.True(resolution.GetProperty("IsLegacyDatabase").GetBoolean());
        Assert.Equal(4, resolution.EnumerateObject().Count());
    }

    private static ProfileCrashReport Report() => ProfileCrashReport.Capture(Environment,
        new(ProfileCrashKind.BrowserProcessExited, ProfileCrashReason.Unexpected, null),
        new ProfileConfig { Id = Guid.NewGuid(), DisplayName = "not-exported" }, TimeSpan.FromSeconds(4), true, 1);

    public void Dispose() { if (Directory.Exists(_paths.Root)) Directory.Delete(_paths.Root, true); }
}
