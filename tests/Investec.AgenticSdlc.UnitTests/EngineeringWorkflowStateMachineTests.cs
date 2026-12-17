using Investec.AgenticSdlc.Application;

namespace Investec.AgenticSdlc.UnitTests;

public class EngineeringWorkflowStateMachineTests
{
    private static readonly EngineeringWorkflowActor Agent = new()
    {
        ActorId = "requirement-agent",
        ActorType = EngineeringWorkflowActorType.Agent
    };

    private static readonly EngineeringWorkflowActor Human = new()
    {
        ActorId = "reviewer-42",
        ActorType = EngineeringWorkflowActorType.Human
    };

    [Fact]
    public void Workflow_FollowsAllowedPathAndRecordsDeterministicTransitionHistory()
    {
        var (machine, _, clock) = CreateMachine();
        var instanceId = Guid.Parse("e6e5bb6e-1d9a-4c94-b3da-7924e42da323");
        var workflow = machine.CreateWorkflow("WI-42", instanceId);

        Assert.Equal(EngineeringWorkflowState.Received, workflow.CurrentState);
        Assert.Equal("WI-42", workflow.WorkItemId);
        Assert.Empty(workflow.TransitionHistory);

        workflow = machine.Transition(instanceId, EngineeringWorkflowState.RequirementAnalysed, Agent, "Requirement report completed.");
        clock.Advance(TimeSpan.FromMinutes(1));
        workflow = machine.Transition(instanceId, EngineeringWorkflowState.ImpactAnalysed, Agent, "Impact report completed.");
        clock.Advance(TimeSpan.FromMinutes(1));
        workflow = machine.Transition(instanceId, EngineeringWorkflowState.AwaitingSpecificationApproval, Agent, "Specification is ready for approval.");
        clock.Advance(TimeSpan.FromMinutes(1));
        workflow = machine.ApproveSpecification(instanceId, Human, "Specification approved.");
        workflow = machine.Transition(instanceId, EngineeringWorkflowState.ImplementationProposed, Agent, "Implementation proposal created.");
        workflow = machine.Transition(instanceId, EngineeringWorkflowState.BuildAndTestsCompleted, Agent, "Build and tests passed.");
        workflow = machine.Transition(instanceId, EngineeringWorkflowState.ReviewCompleted, Agent, "Reviews completed.");
        workflow = machine.Transition(instanceId, EngineeringWorkflowState.AwaitingDeliveryApproval, Agent, "Delivery approval is required.");
        workflow = machine.ApproveDelivery(instanceId, Human, "Delivery approved.");

        Assert.Equal(EngineeringWorkflowState.ReadyForPullRequest, workflow.CurrentState);
        Assert.Equal(9, workflow.TransitionHistory.Count);
        var firstTransition = workflow.TransitionHistory[0];
        Assert.Equal(clock.InitialTime, firstTransition.Timestamp);
        Assert.Equal(EngineeringWorkflowActorType.Agent, firstTransition.ActorType);
        Assert.Equal(EngineeringWorkflowState.Received, firstTransition.PreviousState);
        Assert.Equal(EngineeringWorkflowState.RequirementAnalysed, firstTransition.NewState);
        Assert.Equal("Requirement report completed.", firstTransition.Reason);

        var specificationApproval = workflow.TransitionHistory[3];
        Assert.Equal(EngineeringWorkflowActorType.Human, specificationApproval.ActorType);
        Assert.Equal("reviewer-42", specificationApproval.ActorId);
    }

    [Fact]
    public void Transition_RejectsInvalidStateChangeWithoutMutatingWorkflow()
    {
        var (machine, _, _) = CreateMachine();
        var workflow = machine.CreateWorkflow("WI-43");

        var error = Assert.Throws<InvalidOperationException>(
            () => machine.Transition(
                workflow.InstanceId,
                EngineeringWorkflowState.ImpactAnalysed,
                Agent,
                "Attempt to skip requirement analysis."));

        Assert.Contains("Received", error.Message);
        Assert.Contains("ImpactAnalysed", error.Message);
        var unchanged = machine.GetWorkflow(workflow.InstanceId);
        Assert.Equal(EngineeringWorkflowState.Received, unchanged.CurrentState);
        Assert.Empty(unchanged.TransitionHistory);
    }

    [Fact]
    public void ApprovalAndRejection_RejectAgentActors()
    {
        var (machine, workflow) = CreateAwaitingSpecificationApproval();

        Assert.Throws<InvalidOperationException>(
            () => machine.ApproveSpecification(workflow.InstanceId, Agent, "Agent says approved."));
        Assert.Throws<InvalidOperationException>(
            () => machine.Reject(workflow.InstanceId, Agent, "Agent says rejected."));

        Assert.Equal(
            EngineeringWorkflowState.AwaitingSpecificationApproval,
            machine.GetWorkflow(workflow.InstanceId).CurrentState);
    }

    [Fact]
    public void ApprovalMethods_RequireTheirApprovalGateState()
    {
        var (machine, _, _) = CreateMachine();
        var workflow = machine.CreateWorkflow("WI-44");

        Assert.Throws<InvalidOperationException>(
            () => machine.ApproveSpecification(workflow.InstanceId, Human, "Approve too early."));
        Assert.Throws<InvalidOperationException>(
            () => machine.ApproveDelivery(workflow.InstanceId, Human, "Approve too early."));
        Assert.Equal(EngineeringWorkflowState.Received, machine.GetWorkflow(workflow.InstanceId).CurrentState);
    }

    [Fact]
    public void SpecificationRevisionCycles_AreLimitedAndSeparateFromRetries()
    {
        var (machine, workflow) = CreateAwaitingSpecificationApproval();

        workflow = machine.RequestSpecificationRevision(workflow.InstanceId, Human, "Clarify acceptance criteria.");
        Assert.Equal(1, workflow.SpecificationRevisionCount);
        Assert.Equal(0, workflow.RetryCount);

        workflow = machine.Transition(workflow.InstanceId, EngineeringWorkflowState.ImpactAnalysed, Agent, "Revised impact analysis completed.");
        workflow = machine.Transition(workflow.InstanceId, EngineeringWorkflowState.AwaitingSpecificationApproval, Agent, "Revised specification is ready.");
        workflow = machine.RequestSpecificationRevision(workflow.InstanceId, Human, "Resolve remaining ambiguity.");
        Assert.Equal(2, workflow.SpecificationRevisionCount);

        workflow = machine.Transition(workflow.InstanceId, EngineeringWorkflowState.ImpactAnalysed, Agent, "Second revised impact analysis completed.");
        workflow = machine.Transition(workflow.InstanceId, EngineeringWorkflowState.AwaitingSpecificationApproval, Agent, "Second revision is ready.");

        Assert.Throws<InvalidOperationException>(
            () => machine.RequestSpecificationRevision(workflow.InstanceId, Human, "A third revision is not allowed."));

        workflow = machine.RecordRetry(workflow.InstanceId);
        workflow = machine.RecordRetry(workflow.InstanceId);

        Assert.Equal(2, workflow.SpecificationRevisionCount);
        Assert.Equal(2, workflow.RetryCount);
        Assert.Equal(EngineeringWorkflowState.AwaitingSpecificationApproval, workflow.CurrentState);
    }

    [Fact]
    public void Rejection_IsRecordedAsHumanTransitionAndTerminal()
    {
        var (machine, workflow) = CreateAwaitingSpecificationApproval();

        workflow = machine.Reject(workflow.InstanceId, Human, "The specification is not acceptable.");

        Assert.Equal(EngineeringWorkflowState.Rejected, workflow.CurrentState);
        var rejection = Assert.IsType<EngineeringWorkflowTransition>(workflow.TransitionHistory[^1]);
        Assert.Equal(EngineeringWorkflowActorType.Human, rejection.ActorType);
        Assert.Equal(EngineeringWorkflowState.AwaitingSpecificationApproval, rejection.PreviousState);
        Assert.Equal(EngineeringWorkflowState.Rejected, rejection.NewState);
        Assert.Throws<InvalidOperationException>(() => machine.RecordRetry(workflow.InstanceId));
    }

    private static (EngineeringWorkflowStateMachine Machine, InMemoryEngineeringWorkflowRepository Repository, FixedTimeProvider Clock)
        CreateMachine()
    {
        var repository = new InMemoryEngineeringWorkflowRepository();
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        return (new EngineeringWorkflowStateMachine(repository, clock), repository, clock);
    }

    private static (EngineeringWorkflowStateMachine Machine, EngineeringWorkflowInstance Workflow)
        CreateAwaitingSpecificationApproval()
    {
        var (machine, _, _) = CreateMachine();
        var workflow = machine.CreateWorkflow("WI-45");
        workflow = machine.Transition(workflow.InstanceId, EngineeringWorkflowState.RequirementAnalysed, Agent, "Requirement analysis completed.");
        workflow = machine.Transition(workflow.InstanceId, EngineeringWorkflowState.ImpactAnalysed, Agent, "Impact analysis completed.");
        workflow = machine.Transition(workflow.InstanceId, EngineeringWorkflowState.AwaitingSpecificationApproval, Agent, "Specification is ready.");
        return (machine, workflow);
    }

    private sealed class FixedTimeProvider(DateTimeOffset initialTime) : TimeProvider
    {
        public DateTimeOffset InitialTime { get; } = initialTime;
        private DateTimeOffset CurrentTime { get; set; } = initialTime;

        public override DateTimeOffset GetUtcNow() => CurrentTime;

        public void Advance(TimeSpan duration) => CurrentTime = CurrentTime.Add(duration);
    }
}
