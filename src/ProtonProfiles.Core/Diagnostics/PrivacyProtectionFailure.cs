namespace ProtonProfiles.Core.Diagnostics;

// Closed allowlist metadata only: never URLs, targets, headers or native exception messages.
public enum PrivacyProtectionTrigger
{
    Unknown,
    TargetAutoAttach,
    WorkerInstrumentation,
    WebRtcReadbackViolation,
    AudioReadbackViolation,
    NewTabPreparation,
    ChildWindowPreparation,
    DeferredTabActivation,
    DiagnosticViewPreparation,
    ClientHintsFiltering,
}

public enum PrivacyTargetScope
{
    Unknown,
    MainDocument,
    ChildDocument,
    Frame,
    DiagnosticDocument,
    Page,
    Iframe,
    Worker,
    SharedWorker,
    ServiceWorker,
    Other,
}

public enum PrivacyProtocolStep
{
    None,
    ReadEventPayload,
    SetUserAgentOverride,
    SetHardwareConcurrencyOverride,
    SetTimezoneOverride,
    ConfigureClientHints,
    SetBypassServiceWorker,
    PrepareDocument,
    PrepareWorker,
    SetAutoAttach,
    RunIfWaitingForDebugger,
    CloseServiceWorker,
    ServiceWorkerResumeBatch,
    WorkerDebuggerStep,
}

public sealed record PrivacyProtectionFailure(
    PrivacyProtectionTrigger Trigger,
    PrivacyTargetScope Scope = PrivacyTargetScope.Unknown,
    PrivacyProtocolStep Step = PrivacyProtocolStep.None,
    bool TimedOut = false);
