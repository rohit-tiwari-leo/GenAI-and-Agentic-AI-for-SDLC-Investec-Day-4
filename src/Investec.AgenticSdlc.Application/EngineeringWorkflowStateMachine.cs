namespace Investec.AgenticSdlc.Application;

public interface IEngineeringWorkflowRepository
{
    void Add(EngineeringWorkflowInstance instance);

    EngineeringWorkflowInstance Get(Guid instanceId);

    EngineeringWorkflowInstance Update(
        Guid instanceId,
        Func<EngineeringWorkflowInstance, EngineeringWorkflowInstance> update);
}

public sealed class InMemoryEngineeringWorkflowRepository : IEngineeringWorkflowRepository
{
    private readonly object _sync = new();
    private readonly Dictionary<Guid, EngineeringWorkflowInstance> _instances = [];

    public void Add(EngineeringWorkflowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        lock (_sync)
        {
            if (!_instances.TryAdd(instance.InstanceId, instance))
            {
                throw new InvalidOperationException(
                    $"Workflow instance '{instance.InstanceId}' already exists.");
            }
        }
    }

    public EngineeringWorkflowInstance Get(Guid instanceId)
    {
        if (instanceId == Guid.Empty)
        {
            throw new ArgumentException("Workflow instance ID cannot be empty.", nameof(instanceId));
        }

        lock (_sync)
        {
            return _instances.TryGetValue(instanceId, out var instance)
                ? instance
                : throw new KeyNotFoundException($"Workflow instance '{instanceId}' was not found.");
        }
    }

    public EngineeringWorkflowInstance Update(
        Guid instanceId,
        Func<EngineeringWorkflowInstance, EngineeringWorkflowInstance> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (instanceId == Guid.Empty)
        {
            throw new ArgumentException("Workflow instance ID cannot be empty.", nameof(instanceId));
        }

        lock (_sync)
        {
            if (!_instances.TryGetValue(instanceId, out var current))
            {
                throw new KeyNotFoundException($"Workflow instance '{instanceId}' was not found.");
            }

            var updated = update(current)
                ?? throw new InvalidOperationException("Workflow update cannot return null.");
            if (updated.InstanceId != current.InstanceId
                || !string.Equals(updated.WorkItemId, current.WorkItemId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("A workflow update cannot change its identity.");
            }

            _instances[instanceId] = updated;
            return updated;
        }
    }
}

public sealed class EngineeringWorkflowStateMachine
{
    public const int MaximumSpecificationRevisionCycles = 2;

    private static readonly IReadOnlyDictionary<EngineeringWorkflowState, IReadOnlySet<EngineeringWorkflowState>>
        AllowedTransitions = new Dictionary<EngineeringWorkflowState, IReadOnlySet<EngineeringWorkflowState>>
        {
            [EngineeringWorkflowState.Received] = States(
                EngineeringWorkflowState.RequirementAnalysed,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.RequirementAnalysed] = States(
                EngineeringWorkflowState.AwaitingRequirementReview,
                EngineeringWorkflowState.ImpactAnalysed,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.AwaitingRequirementReview] = States(
                EngineeringWorkflowState.ImpactAnalysisInProgress,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.ImpactAnalysisInProgress] = States(
                EngineeringWorkflowState.AwaitingRequirementReview,
                EngineeringWorkflowState.ImpactAnalysisFailed,
                EngineeringWorkflowState.ImpactAnalysed,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.ImpactAnalysisFailed] = States(
                EngineeringWorkflowState.ImpactAnalysisInProgress,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.ImpactAnalysed] = States(
                EngineeringWorkflowState.AwaitingSpecificationApproval,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.AwaitingSpecificationApproval] = States(
                EngineeringWorkflowState.ApprovedForImplementation,
                EngineeringWorkflowState.RequirementAnalysed,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.ApprovedForImplementation] = States(
                EngineeringWorkflowState.ImplementationProposed,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.ImplementationProposed] = States(
                EngineeringWorkflowState.BuildAndTestsCompleted,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.BuildAndTestsCompleted] = States(
                EngineeringWorkflowState.ReviewCompleted,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.ReviewCompleted] = States(
                EngineeringWorkflowState.AwaitingDeliveryApproval,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.AwaitingDeliveryApproval] = States(
                EngineeringWorkflowState.ReadyForPullRequest,
                EngineeringWorkflowState.Rejected,
                EngineeringWorkflowState.Failed),
            [EngineeringWorkflowState.ReadyForPullRequest] = States(),
            [EngineeringWorkflowState.Rejected] = States(),
            [EngineeringWorkflowState.Failed] = States()
        };

    private readonly IEngineeringWorkflowRepository _repository;
    private readonly TimeProvider _timeProvider;

    public EngineeringWorkflowStateMachine(
        IEngineeringWorkflowRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public EngineeringWorkflowInstance CreateWorkflow(string workItemId, Guid? instanceId = null)
    {
        var instance = EngineeringWorkflowInstance.Create(workItemId, instanceId);
        _repository.Add(instance);
        return instance;
    }

    public EngineeringWorkflowInstance GetWorkflow(Guid instanceId)
    {
        return _repository.Get(instanceId);
    }

    public static bool CanTransition(
        EngineeringWorkflowState currentState,
        EngineeringWorkflowState newState)
    {
        return AllowedTransitions.TryGetValue(currentState, out var allowedStates)
            && allowedStates.Contains(newState);
    }

    public EngineeringWorkflowInstance Transition(
        Guid instanceId,
        EngineeringWorkflowState newState,
        EngineeringWorkflowActor actor,
        string reason)
    {
        ValidateActor(actor);
        ValidateReason(reason);
        ValidateState(newState);

        if (newState is EngineeringWorkflowState.ApprovedForImplementation
            or EngineeringWorkflowState.ReadyForPullRequest
            or EngineeringWorkflowState.Rejected)
        {
            throw new InvalidOperationException(
                $"Transition to '{newState}' requires an explicit human decision.");
        }

        return _repository.Update(
            instanceId,
            current =>
            {
                if (current.CurrentState == EngineeringWorkflowState.AwaitingSpecificationApproval
                    && newState == EngineeringWorkflowState.RequirementAnalysed)
                {
                    throw new InvalidOperationException(
                        "Specification revisions require RequestSpecificationRevision and a human decision.");
                }

                return ApplyTransition(current, newState, actor, reason, incrementSpecificationRevision: false);
            });
    }

    public EngineeringWorkflowInstance ApproveSpecification(
        Guid instanceId,
        EngineeringWorkflowActor actor,
        string reason)
    {
        EnsureHumanDecision(actor, reason);
        return _repository.Update(
            instanceId,
            current =>
            {
                RequireState(current, EngineeringWorkflowState.AwaitingSpecificationApproval);
                return ApplyTransition(
                    current,
                    EngineeringWorkflowState.ApprovedForImplementation,
                    actor,
                    reason,
                    incrementSpecificationRevision: false);
            });
    }

    public EngineeringWorkflowInstance ApproveDelivery(
        Guid instanceId,
        EngineeringWorkflowActor actor,
        string reason)
    {
        EnsureHumanDecision(actor, reason);
        return _repository.Update(
            instanceId,
            current =>
            {
                RequireState(current, EngineeringWorkflowState.AwaitingDeliveryApproval);
                return ApplyTransition(
                    current,
                    EngineeringWorkflowState.ReadyForPullRequest,
                    actor,
                    reason,
                    incrementSpecificationRevision: false);
            });
    }

    public EngineeringWorkflowInstance Reject(
        Guid instanceId,
        EngineeringWorkflowActor actor,
        string reason)
    {
        EnsureHumanDecision(actor, reason);
        return _repository.Update(
            instanceId,
            current => ApplyTransition(
                current,
                EngineeringWorkflowState.Rejected,
                actor,
                reason,
                incrementSpecificationRevision: false));
    }

    public EngineeringWorkflowInstance RequestSpecificationRevision(
        Guid instanceId,
        EngineeringWorkflowActor actor,
        string reason)
    {
        EnsureHumanDecision(actor, reason);
        return _repository.Update(
            instanceId,
            current =>
            {
                RequireState(current, EngineeringWorkflowState.AwaitingSpecificationApproval);
                if (current.SpecificationRevisionCount >= MaximumSpecificationRevisionCycles)
                {
                    throw new InvalidOperationException(
                        $"A maximum of {MaximumSpecificationRevisionCycles} specification revision cycles is allowed.");
                }

                return ApplyTransition(
                    current,
                    EngineeringWorkflowState.RequirementAnalysed,
                    actor,
                    reason,
                    incrementSpecificationRevision: true);
            });
    }

    public EngineeringWorkflowInstance RecordRetry(Guid instanceId)
    {
        return _repository.Update(
            instanceId,
            current =>
            {
                if (IsTerminal(current.CurrentState))
                {
                    throw new InvalidOperationException(
                        $"Retries cannot be recorded when workflow state is '{current.CurrentState}'.");
                }

                return current.WithRetry();
            });
    }

    private EngineeringWorkflowInstance ApplyTransition(
        EngineeringWorkflowInstance current,
        EngineeringWorkflowState newState,
        EngineeringWorkflowActor actor,
        string reason,
        bool incrementSpecificationRevision)
    {
        if (!CanTransition(current.CurrentState, newState))
        {
            throw new InvalidOperationException(
                $"Transition from '{current.CurrentState}' to '{newState}' is not allowed.");
        }

        var transition = new EngineeringWorkflowTransition
        {
            Timestamp = _timeProvider.GetUtcNow(),
            ActorId = actor.ActorId,
            ActorType = actor.ActorType,
            PreviousState = current.CurrentState,
            NewState = newState,
            Reason = reason
        };

        return current.WithTransition(transition, incrementSpecificationRevision);
    }

    private static void EnsureHumanDecision(EngineeringWorkflowActor actor, string reason)
    {
        ValidateActor(actor);
        ValidateReason(reason);
        if (actor.ActorType != EngineeringWorkflowActorType.Human)
        {
            throw new InvalidOperationException("Only a human actor can approve, reject, or request specification revisions.");
        }
    }

    private static void ValidateActor(EngineeringWorkflowActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor.ActorId);
        if (!Enum.IsDefined(actor.ActorType))
        {
            throw new ArgumentException("Actor type is invalid.", nameof(actor));
        }
    }

    private static void ValidateReason(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
    }

    private static void ValidateState(EngineeringWorkflowState state)
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Workflow state is invalid.");
        }
    }

    private static void RequireState(
        EngineeringWorkflowInstance instance,
        EngineeringWorkflowState expectedState)
    {
        if (instance.CurrentState != expectedState)
        {
            throw new InvalidOperationException(
                $"Decision requires state '{expectedState}', but workflow is in '{instance.CurrentState}'.");
        }
    }

    private static bool IsTerminal(EngineeringWorkflowState state)
    {
        return state is EngineeringWorkflowState.ReadyForPullRequest
            or EngineeringWorkflowState.Rejected
            or EngineeringWorkflowState.Failed;
    }

    private static IReadOnlySet<EngineeringWorkflowState> States(
        params EngineeringWorkflowState[] states)
    {
        return new HashSet<EngineeringWorkflowState>(states);
    }
}
