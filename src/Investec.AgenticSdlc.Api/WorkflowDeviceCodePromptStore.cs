using System.Collections.Concurrent;
using Investec.AgenticSdlc.Agents;

namespace Investec.AgenticSdlc.Api;

public sealed class WorkflowDeviceCodePromptStore : IDisposable
{
    private readonly ConcurrentDictionary<Guid, AzureDeviceCodePrompt> _prompts = new();

    public WorkflowDeviceCodePromptStore() => AzureCredentialFactory.DeviceCodePrompted += OnDeviceCodePrompted;

    public AzureDeviceCodePrompt? Get(Guid workflowId)
        => _prompts.TryGetValue(workflowId, out var prompt) ? prompt : null;

    public void Clear(Guid workflowId) => _prompts.TryRemove(workflowId, out _);

    private void OnDeviceCodePrompted(Guid? operationId, AzureDeviceCodePrompt prompt)
    {
        if (operationId is not null) _prompts[operationId.Value] = prompt;
    }

    public void Dispose() => AzureCredentialFactory.DeviceCodePrompted -= OnDeviceCodePrompted;
}
