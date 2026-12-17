using System.Collections.Concurrent;
using Investec.AgenticSdlc.Application;

namespace Investec.AgenticSdlc.Api;

public sealed class WorkItemFetchConfirmationStore
{
    private static readonly TimeSpan ConfirmationLifetime = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<Guid, (EngineeringWorkflowWorkItem WorkItem, DateTimeOffset ExpiresAt)> _items = new();

    public Guid Add(EngineeringWorkflowWorkItem workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        var token = Guid.NewGuid();
        _items[token] = (workItem, DateTimeOffset.UtcNow.Add(ConfirmationLifetime));
        return token;
    }

    public bool TryConsume(Guid token, string expectedWorkItemId, out EngineeringWorkflowWorkItem? workItem)
    {
        workItem = null;
        if (!_items.TryGetValue(token, out var entry)) return false;
        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            _items.TryRemove(token, out _);
            return false;
        }

        if (!string.Equals(entry.WorkItem.WorkItemId, expectedWorkItemId, StringComparison.Ordinal)) return false;
        if (!_items.TryRemove(token, out entry)) return false;
        workItem = entry.WorkItem;
        return true;
    }
}
