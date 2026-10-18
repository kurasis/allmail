using ProtonProfiles.Core.Privacy;

namespace ProtonProfiles.Core.Tests;

public sealed class FetchRequestTrackerTests
{
    [Fact]
    public void Concurrent_and_late_duplicate_delivery_cannot_claim_the_same_request_twice()
    {
        var tracker = new FetchRequestTracker();
        Assert.True(tracker.TryBegin("", "request"));
        Assert.False(tracker.TryBegin("", "request"));
        tracker.Complete("", "request");
        Assert.False(tracker.TryBegin("", "request"));
        Assert.True(tracker.TryBegin("", "redirect-hop")); // Fetch assigns a new ID to each redirect hop.
        Assert.True(tracker.TryBegin("child", "request"));
    }

    [Fact]
    public void Terminal_evidence_is_not_consumed_by_first_observer_and_is_scoped_to_session()
    {
        var tracker = new FetchRequestTracker();
        tracker.NetworkTerminated("", "network");
        Assert.True(tracker.IsTerminal("", "network"));
        Assert.True(tracker.IsTerminal("", "network"));
        Assert.False(tracker.IsTerminal("child", "network"));
        Assert.False(tracker.IsTerminal("", null));
        Assert.False(tracker.IsTerminal("", "unknown"));
    }

    [Fact]
    public void Capacity_evicts_oldest_entry_instead_of_erasing_recent_terminal_evidence()
    {
        var tracker = new FetchRequestTracker(3);
        foreach (var id in new[] { "a", "b", "c", "d" })
        { tracker.NetworkTerminated("", id); Assert.True(tracker.TryBegin("", id)); tracker.Complete("", id); }
        Assert.False(tracker.IsTerminal("", "a"));
        Assert.True(tracker.TryBegin("", "a"));
        foreach (var id in new[] { "b", "c", "d" })
        { Assert.True(tracker.IsTerminal("", id)); Assert.False(tracker.TryBegin("", id)); }
    }

    [Fact]
    public void Detached_session_discards_pending_and_history_without_affecting_other_sessions()
    {
        var tracker = new FetchRequestTracker(3);
        foreach (var session in new[] { "old", "other" })
        { tracker.NetworkTerminated(session, "network"); tracker.TryBegin(session, "done"); tracker.Complete(session, "done"); tracker.TryBegin(session, "pending"); }
        tracker.Forget("old");
        tracker.Complete("old", "pending"); // Late continuation of detached target must not reinsert history.
        Assert.True(tracker.TryBegin("old", "done")); Assert.True(tracker.TryBegin("old", "pending"));
        Assert.False(tracker.IsTerminal("old", "network"));
        Assert.True(tracker.IsTerminal("other", "network")); Assert.False(tracker.TryBegin("other", "done"));
    }
}
