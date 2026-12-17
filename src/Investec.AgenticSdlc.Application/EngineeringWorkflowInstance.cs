namespace Investec.AgenticSdlc.Application;

public sealed class EngineeringWorkflowInstance
{
    private EngineeringWorkflowInstance(
        Guid instanceId,
        string workItemId,
        EngineeringWorkflowState currentState,
        IEnumerable<EngineeringWorkflowTransition> transitionHistory,
        int specificationRevisionCount,
        int retryCount)
    {
        InstanceId = instanceId;
        WorkItemId = workItemId;
        CurrentState = currentState;
        TransitionHistory = Array.AsReadOnly(transitionHistory.ToArray());
        SpecificationRevisionCount = specificationRevisionCount;
        RetryCount = retryCount;
    }

    public Guid InstanceId { get; }
    public string WorkItemId { get; }
    public EngineeringWorkflowState CurrentState { get; }
    public IReadOnlyList<EngineeringWorkflowTransition> TransitionHistory { get; }
    public int SpecificationRevisionCount { get; }
    public int RetryCount { get; }

    public static EngineeringWorkflowInstance Create(string workItemId, Guid? instanceId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workItemId);

        var id = instanceId ?? Guid.NewGuid();
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Workflow instance ID cannot be empty.", nameof(instanceId));
        }

        return new EngineeringWorkflowInstance(
            id,
            workItemId,
            EngineeringWorkflowState.Received,
            [],
            specificationRevisionCount: 0,
            retryCount: 0);
    }

    internal EngineeringWorkflowInstance WithTransition(
        EngineeringWorkflowTransition transition,
        bool incrementSpecificationRevision)
    {
        if (transition.PreviousState != CurrentState)
        {
            throw new InvalidOperationException("Transition previous state does not match the workflow instance.");
        }

        return new EngineeringWorkflowInstance(
            InstanceId,
            WorkItemId,
            transition.NewState,
            TransitionHistory.Append(transition),
            SpecificationRevisionCount + (incrementSpecificationRevision ? 1 : 0),
            RetryCount);
    }

    internal EngineeringWorkflowInstance WithRetry()
    {
        return new EngineeringWorkflowInstance(
            InstanceId,
            WorkItemId,
            CurrentState,
            TransitionHistory,
            SpecificationRevisionCount,
            checked(RetryCount + 1));
    }
}
