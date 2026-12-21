namespace Investec.AgenticSdlc.Application;

public enum EngineeringWorkflowState
{
    Received,
    RequirementAnalysed,
    AwaitingRequirementReview,
    ImpactAnalysisInProgress,
    ImpactAnalysisFailed,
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
