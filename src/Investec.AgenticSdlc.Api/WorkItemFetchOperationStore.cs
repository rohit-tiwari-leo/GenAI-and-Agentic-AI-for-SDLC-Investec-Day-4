using System.Collections.Concurrent;
using Investec.AgenticSdlc.Agents;
using Investec.AgenticSdlc.Application;

namespace Investec.AgenticSdlc.Api;

public sealed class WorkItemFetchOperationStore : IDisposable
{
    private static readonly TimeSpan OperationLifetime = TimeSpan.FromHours(1);
    private readonly ConcurrentDictionary<Guid, FetchOperation> _operations = new();
    private readonly WorkItemFetchConfirmationStore _confirmations;

    public WorkItemFetchOperationStore(WorkItemFetchConfirmationStore confirmations)
    {
        _confirmations = confirmations;
        AzureCredentialFactory.DeviceCodePrompted += OnDeviceCodePrompted;
    }

    public Guid Start(string workItemId, IWorkItemProvider provider)
    {
        var id = Guid.NewGuid();
        var operation = new FetchOperation(id, workItemId);
        _operations[id] = operation;
        operation.AddActivity("Azure DevOps", $"Requesting work item #{workItemId} from the configured project.");
        _ = FetchAsync(operation, provider);
        return id;
    }

    public FetchOperationSnapshot? Get(Guid id)
    {
        if (!_operations.TryGetValue(id, out var operation)) return null;
        if (operation.CreatedAt.Add(OperationLifetime) < DateTimeOffset.UtcNow)
        {
            _operations.TryRemove(id, out _);
            return null;
        }
        return operation.Snapshot();
    }

    private async Task FetchAsync(FetchOperation operation, IWorkItemProvider provider)
    {
        using var scope = AzureCredentialFactory.BeginDeviceCodeOperation(operation.Id);
        try
        {
            var item = await provider.GetByIdAsync(operation.WorkItemId, CancellationToken.None);
            if (item is null)
            {
                operation.Fail($"Azure DevOps work item {operation.WorkItemId} was not found.");
                return;
            }

            var token = _confirmations.Add(item);
            operation.Succeed(item, token);
        }
        catch (Exception ex)
        {
            operation.Fail(ex.Message);
        }
    }

    private void OnDeviceCodePrompted(Guid? operationId, AzureDeviceCodePrompt prompt)
    {
        if (operationId is not null && _operations.TryGetValue(operationId.Value, out var operation))
            operation.SetDeviceCode(prompt);
    }

    public void Dispose() => AzureCredentialFactory.DeviceCodePrompted -= OnDeviceCodePrompted;

    private sealed class FetchOperation(Guid id, string workItemId)
    {
        private readonly object _gate = new();
        private readonly List<FetchActivity> _activities = [];
        private string _status = "Running";
        private string? _error;
        private FetchedWorkItem? _workItem;
        private Guid? _fetchToken;
        private AzureDeviceCodePrompt? _deviceCodePrompt;
        public Guid Id { get; } = id;
        public string WorkItemId { get; } = workItemId;
        public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow;

        public void AddActivity(string stage, string message)
        {
            lock (_gate) _activities.Add(new(DateTimeOffset.UtcNow, stage, message));
        }

        public void SetDeviceCode(AzureDeviceCodePrompt prompt)
        {
            lock (_gate)
            {
                _status = "AwaitingSignIn";
                _deviceCodePrompt = prompt;
                _activities.Add(new(DateTimeOffset.UtcNow, "Microsoft sign-in",
                    $"Authentication is required for {prompt.Purpose}. Open the sign-in page, enter the code, then return here; the fetch will continue automatically.", prompt));
            }
        }

        public void Succeed(EngineeringWorkflowWorkItem item, Guid fetchToken)
        {
            lock (_gate)
            {
                _status = "Succeeded";
                _workItem = FetchedWorkItem.From(item);
                _fetchToken = fetchToken;
                _activities.Add(new(DateTimeOffset.UtcNow, "Azure DevOps",
                    $"Fetched '{item.Title}' ({item.Type}, {item.State}); assigned to {item.AssignedToOrUnassigned}."));
            }
        }

        public void Fail(string error)
        {
            lock (_gate)
            {
                _status = "Failed";
                _error = error;
                _activities.Add(new(DateTimeOffset.UtcNow, "Azure DevOps", $"Fetch failed: {error}"));
            }
        }

        public FetchOperationSnapshot Snapshot()
        {
            lock (_gate) return new(Id, WorkItemId, _status, _error, _workItem, _fetchToken,
                _deviceCodePrompt, _activities.ToArray());
        }
    }
}

public sealed record FetchOperationStarted(Guid OperationId);
public sealed record FetchOperationSnapshot(Guid OperationId, string WorkItemId, string Status, string? Error,
    FetchedWorkItem? WorkItem, Guid? FetchToken, AzureDeviceCodePrompt? DeviceCodePrompt,
    IReadOnlyList<FetchActivity> ActivityLog);
public sealed record FetchActivity(DateTimeOffset Timestamp, string Stage, string Message,
    AzureDeviceCodePrompt? DeviceCodePrompt = null);
public sealed record FetchedWorkItem(string WorkItemId, string Content, bool SensitiveContentRedacted,
    string Title, string Type, string State, string AssignedTo, string Description, string AcceptanceCriteria)
{
    public string AssignedToOrUnassigned => string.IsNullOrWhiteSpace(AssignedTo) ? "Unassigned" : AssignedTo;
    public static FetchedWorkItem From(EngineeringWorkflowWorkItem item) => new(item.WorkItemId, item.Content,
        item.SensitiveContentRedacted, item.Title, item.Type, item.State, item.AssignedTo, item.Description,
        item.AcceptanceCriteria);
}
