namespace Investec.AgenticSdlc.Application;

public enum EngineeringWorkflowState
{
    Received,
    RequirementAnalysed,
    AwaitingRequirementReview,
    ImpactAnalysisInProgress,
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
