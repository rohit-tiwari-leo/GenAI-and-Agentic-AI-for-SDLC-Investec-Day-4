namespace Investec.AgenticSdlc.Application;

public enum EngineeringWorkflowActorType
{
    Human,
    Agent,
    System
}

public sealed record EngineeringWorkflowActor
{
    public required string ActorId { get; init; }
    public required EngineeringWorkflowActorType ActorType { get; init; }
}

public sealed record EngineeringWorkflowTransition
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string ActorId { get; init; }
    public required EngineeringWorkflowActorType ActorType { get; init; }
    public required EngineeringWorkflowState PreviousState { get; init; }
    public required EngineeringWorkflowState NewState { get; init; }
    public required string Reason { get; init; }
}
