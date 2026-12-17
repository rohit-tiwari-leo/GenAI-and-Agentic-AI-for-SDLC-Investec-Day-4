namespace Investec.AgenticSdlc.Application;

public enum EngineeringWorkflowState
{
    Received,
    RequirementAnalysed,
    AwaitingRequirementReview,
    ImpactAnalysed,
    AwaitingSpecificationApproval,
    ApprovedForImplementation,
    ImplementationProposed,
    BuildAndTestsCompleted,
    ReviewCompleted,
    AwaitingDeliveryApproval,
    ReadyForPullRequest,
    Rejected,
    Failed
}
