namespace ProtonProfiles.Core.Privacy;

/// <summary>STA-owned Fetch bookkeeping. IDs stay in memory; bounded FIFO history never clears all recent evidence.</summary>
public sealed class FetchRequestTracker
{
    private readonly int _capacity;
    private readonly HashSet<(string Session, string Id)> _active = [];
    private readonly HashSet<(string Session, string Id)> _handled = [];
    private readonly Queue<(string Session, string Id)> _handledOrder = [];
    private readonly HashSet<(string Session, string Id)> _terminal = [];
    private readonly Queue<(string Session, string Id)> _terminalOrder = [];

    public FetchRequestTracker(int capacity = 8192)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
    }

    public bool TryBegin(string session, string fetchId) => !_handled.Contains((session, fetchId)) && _active.Add((session, fetchId));

    public void Complete(string session, string fetchId)
    {
        if (_active.Remove((session, fetchId))) Remember(_handled, _handledOrder, (session, fetchId));
    }

    public void NetworkTerminated(string session, string networkId) => Remember(_terminal, _terminalOrder, (session, networkId));
    public bool IsTerminal(string session, string? networkId) => networkId is not null && _terminal.Contains((session, networkId));

    public void Forget(string session)
    {
        _active.RemoveWhere(key => key.Session == session);
        _handled.RemoveWhere(key => key.Session == session);
        _terminal.RemoveWhere(key => key.Session == session);
        RetainOthers(_handledOrder, session);
        RetainOthers(_terminalOrder, session);
    }

    private void Remember(HashSet<(string Session, string Id)> set, Queue<(string Session, string Id)> order, (string Session, string Id) key)
    {
        if (!set.Add(key)) return;
        order.Enqueue(key);
        if (order.Count > _capacity) set.Remove(order.Dequeue());
    }

    private static void RetainOthers(Queue<(string Session, string Id)> order, string session)
    {
        var retained = order.Where(key => key.Session != session).ToArray();
        order.Clear();
        foreach (var key in retained) order.Enqueue(key);
    }
}
