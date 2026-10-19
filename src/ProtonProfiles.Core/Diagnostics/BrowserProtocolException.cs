namespace ProtonProfiles.Core.Diagnostics;

public enum BrowserProtocolOperation { ReadPausedRequest, ContinueRequest, FilterRequestHeaders }

/// <summary>Allowlisted protocol facts only: never identifiers, URLs, headers or native error messages.</summary>
public sealed record BrowserProtocolFailure(BrowserProtocolOperation Operation, bool HeadersChanged,
    bool HasNetworkId, bool ChildSession, bool BlockRequestSucceeded)
{
    public int? BlockRequestHResult { get; init; }
    public bool CollectorView { get; init; }
    public string? BlockRequestHResultHex => BlockRequestHResult is { } code ? $"0x{code:X8}" : null;
}

public sealed class BrowserProtocolException : Exception
{
    public BrowserProtocolFailure Failure { get; }
    public BrowserProtocolException(Exception inner, BrowserProtocolFailure failure) : base("Browser request filtering failed.", inner)
    {
        Failure = failure;
        HResult = inner.HResult;
    }
    public override string ToString() => Message; // The inner exception may contain request data.
}
