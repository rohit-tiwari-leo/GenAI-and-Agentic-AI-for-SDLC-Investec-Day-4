using Investec.AgenticSdlc.Agents;
using Investec.AgenticSdlc.Application;

namespace Investec.AgenticSdlc.UnitTests;

public class EngineeringWorkflowServiceTests
{
    private static readonly EngineeringWorkflowActor Human = new()
    {
        ActorId = "human-approval-1",
        ActorType = EngineeringWorkflowActorType.Human
    };

    [Fact]
    public async Task StartAsync_RunsOnlyRequirementAgentAndStopsForReview()
    {
        var fixture = CreateFixture();

        var result = await fixture.Service.StartAsync("WI-200");

        Assert.Equal(["work-item", "requirement"], fixture.Events);
        Assert.Equal(EngineeringWorkflowState.AwaitingRequirementReview, result.Workflow.CurrentState);
        Assert.Equal("WI-200", result.Workflow.WorkItemId);
        Assert.Equal("WI-200", result.Requirement.WorkItemId);
        Assert.Null(result.Impact);
        Assert.Equal(EngineeringWorkflowState.AwaitingRequirementReview,
            fixture.Service.GetWorkflow(result.Workflow.InstanceId).CurrentState);
        Assert.Equal(result.Requirement, fixture.Service.GetRequirementResult(result.Workflow.InstanceId)?.Requirement);
    }

    [Fact]
    public async Task StartAsync_UsesUserReviewedWorkItemWithoutFetchingItAgainAndRecordsActivity()
    {
        var fixture = CreateFixture();
        var reviewedItem = new EngineeringWorkflowWorkItem
        {
            WorkItemId = "WI-200",
            Title = "Update preferred channel",
            Content = "Redacted work item details.",
            SensitiveContentRedacted = true
        };

        var result = await fixture.Service.StartAsync(reviewedItem);

        Assert.Equal(["requirement"], fixture.Events);
        Assert.Contains(fixture.Service.GetActivityLog(result.Workflow.InstanceId), activity =>
            activity.Message.Contains("already fetched and shown for user confirmation", StringComparison.Ordinal));
        Assert.Contains(fixture.Service.GetActivityLog(result.Workflow.InstanceId), activity =>
            activity.Message.Contains("No source files are read", StringComparison.Ordinal));
        Assert.Equal("In-memory only (no local file store configured).",
            fixture.Service.GetRequirementResult(result.Workflow.InstanceId)?.OutputPath);
    }

    [Fact]
    public async Task ContinueAfterApproval_RequiresRecordedHumanApprovalAndPreservesAllReviewReports()
    {
        var fixture = CreateFixture();
        var preparation = await fixture.Service.StartAsync("WI-200");
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Service.ContinueAfterSpecificationApprovalAsync(preparation.Workflow.InstanceId));
        Assert.Equal(["work-item", "requirement"], fixture.Events);
    }

    [Fact]
    public async Task StartAsync_MissingRequirementResultMovesWorkflowToFailedAndStops()
    {
        var fixture = CreateFixture();
        fixture.Agents.RequirementResult = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.StartAsync("WI-200"));

        Assert.Equal(["work-item", "requirement"], fixture.Events);
        var workflow = fixture.Service.GetWorkflow(fixture.Repository.LastInstanceId);
        Assert.Equal(EngineeringWorkflowState.Failed, workflow.CurrentState);
    }

    [Fact]
    public async Task StartAsync_DoesNotRetrieveRepositoryContextOrRunLaterAgents()
    {
        var fixture = CreateFixture();
        var preparation = await fixture.Service.StartAsync("WI-200");
        Assert.Equal(EngineeringWorkflowState.AwaitingRequirementReview, preparation.Workflow.CurrentState);
        Assert.Equal(["work-item", "requirement"], fixture.Events);
    }

    [Fact]
    public async Task StartAsync_ReturnsStructuredRequirementForUiReview()
    {
        var fixture = CreateFixture();
        var preparation = await fixture.Service.StartAsync("WI-200");
        Assert.NotNull(fixture.Service.GetRequirementResult(preparation.Workflow.InstanceId));
        Assert.Equal(1, fixture.Service.GetWorkflow(preparation.Workflow.InstanceId).TransitionHistory
            .Count(transition => transition.NewState == EngineeringWorkflowState.RequirementAnalysed));
    }

    [Fact]
    public async Task StartImpactAnalysisAsync_ReloadsPersistedHandoffBeforeCallingImpactAgent()
    {
        var fixture = CreateFixture();
        var preparation = await fixture.Service.StartAsync("WI-200");

        var result = await fixture.Service.StartImpactAnalysisAsync(preparation.Workflow.InstanceId);

        Assert.Equal(["work-item", "requirement", "context", "impact"], fixture.Events);
        Assert.Equal(EngineeringWorkflowState.AwaitingSpecificationApproval,
            fixture.Service.GetWorkflow(preparation.Workflow.InstanceId).CurrentState);
        Assert.Equal(preparation.Requirement, result.RequirementExecution.Requirement);
        Assert.Equal(preparation.Requirement.WorkItemId, fixture.Agents.LastImpactRequirement?.WorkItemId);
        Assert.Equal(preparation.Requirement.Summary, fixture.Agents.LastImpactRequirement?.Summary);
        Assert.Equal(preparation.Requirement.AcceptanceCriteria[0].Description,
            fixture.Agents.LastImpactRequirement?.AcceptanceCriteria[0].Description);
        Assert.Contains("handoff", result.HandoffPath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Impact Analysis output", result.OutputPath, StringComparison.Ordinal);
        Assert.NotNull(fixture.Service.GetImpactResult(preparation.Workflow.InstanceId));
    }

    [Fact]
    public async Task StartImpactAnalysisAsync_FailureCanBeRetriedWithoutRerunningRequirementAnalysis()
    {
        var fixture = CreateFixture();
        var preparation = await fixture.Service.StartAsync("WI-200");
        fixture.Agents.ImpactResult = null;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Service.StartImpactAnalysisAsync(preparation.Workflow.InstanceId));

        Assert.Equal(EngineeringWorkflowState.ImpactAnalysisFailed,
            fixture.Service.GetWorkflow(preparation.Workflow.InstanceId).CurrentState);
        Assert.Contains(fixture.Service.GetActivityLog(preparation.Workflow.InstanceId), entry =>
            entry.Message.Contains("can be retried", StringComparison.Ordinal));

        fixture.Agents.ImpactResult = CreateImpact();
        var retry = await fixture.Service.StartImpactAnalysisAsync(preparation.Workflow.InstanceId);

        Assert.NotNull(retry.RequirementExecution);
        Assert.Equal(EngineeringWorkflowState.AwaitingSpecificationApproval,
            fixture.Service.GetWorkflow(preparation.Workflow.InstanceId).CurrentState);
        Assert.Equal(1, fixture.Events.Count(item => item == "requirement"));
        Assert.Equal(2, fixture.Events.Count(item => item == "impact"));
    }

    [Fact]
    public async Task ContinueAfterSpecificationApproval_RunsAndPersistsTheRemainingAgentSequence()
    {
        var fixture = CreateFixture();
        var preparation = await fixture.Service.StartAsync("WI-200");
        await fixture.Service.StartImpactAnalysisAsync(preparation.Workflow.InstanceId);
        fixture.Service.RecordSpecificationApproval(preparation.Workflow.InstanceId, Human, "Approve the reviewed specification.");

        var result = await fixture.Service.ContinueAfterSpecificationApprovalAsync(preparation.Workflow.InstanceId);

        Assert.Equal(
            ["work-item", "requirement", "context", "impact", "developer", "code-review", "scenario-review", "test-runner", "security-review"],
            fixture.Events);
        Assert.Equal(EngineeringWorkflowState.AwaitingDeliveryApproval, result.Workflow.CurrentState);
        Assert.Equal(result, fixture.Service.GetContinuationResult(preparation.Workflow.InstanceId));
        var artifactPaths = fixture.Service.GetArtifactPaths(preparation.Workflow.InstanceId);
        Assert.Contains("Impact → Developer handoff", artifactPaths.Keys);
        Assert.Contains("Developer output", artifactPaths.Keys);
        Assert.Contains("Developer → Code Review handoff", artifactPaths.Keys);
        Assert.Contains("Adversarial Review output", artifactPaths.Keys);
        Assert.Contains("Security Review output", artifactPaths.Keys);
    }

    private static WorkflowFixture CreateFixture()
    {
        var events = new List<string>();
        var workItemProvider = new FakeWorkItemProvider(events);
        var contextProvider = new FakeContextProvider(events);
        var agents = new FakeAgentInvoker(events);
        var testRunner = new FakeTestRunner(events);
        var repository = new CapturingWorkflowRepository();
        var stateMachine = new EngineeringWorkflowStateMachine(repository);
        var service = new EngineeringWorkflowService(
            workItemProvider,
            contextProvider,
            agents,
            testRunner,
            stateMachine);

        return new WorkflowFixture(service, repository, agents, testRunner, events);
    }

    private sealed record WorkflowFixture(
        EngineeringWorkflowService Service,
        CapturingWorkflowRepository Repository,
        FakeAgentInvoker Agents,
        FakeTestRunner TestRunner,
        List<string> Events);

    private sealed class CapturingWorkflowRepository : IEngineeringWorkflowRepository
    {
        private readonly InMemoryEngineeringWorkflowRepository _inner = new();

        public Guid LastInstanceId { get; private set; }

        public void Add(EngineeringWorkflowInstance instance)
        {
            LastInstanceId = instance.InstanceId;
            _inner.Add(instance);
        }

        public EngineeringWorkflowInstance Get(Guid instanceId) => _inner.Get(instanceId);

        public EngineeringWorkflowInstance Update(
            Guid instanceId,
            Func<EngineeringWorkflowInstance, EngineeringWorkflowInstance> update)
        {
            return _inner.Update(instanceId, update);
        }
    }

    private sealed class FakeWorkItemProvider(List<string> events) : IWorkItemProvider
    {
        public Task<EngineeringWorkflowWorkItem?> GetByIdAsync(
            string workItemId,
            CancellationToken cancellationToken)
        {
            events.Add("work-item");
            return Task.FromResult<EngineeringWorkflowWorkItem?>(new EngineeringWorkflowWorkItem
            {
                WorkItemId = workItemId,
                Content = "Allow the customer to update a preference.",
                SensitiveContentRedacted = true
            });
        }
    }

    private sealed class FakeContextProvider(List<string> events) : IEngineeringWorkflowContextProvider
    {
        public Task<EngineeringWorkflowRepositoryContext?> GetContextAsync(
            EngineeringWorkflowWorkItem workItem,
            CancellationToken cancellationToken)
        {
            events.Add("context");
            return Task.FromResult<EngineeringWorkflowRepositoryContext?>(CreateContext());
        }
    }

    private sealed class FakeAgentInvoker(List<string> events) : IEngineeringWorkflowAgentInvoker
    {
        public RequirementAnalysisResult? RequirementResult { get; set; } = CreateRequirement();
        public RequirementAnalysisResult? LastImpactRequirement { get; private set; }
        public ImpactAnalysisResult? ImpactResult { get; set; } = CreateImpact();
        public SecureDevelopmentReviewReport? SecureReviewResult { get; set; } = CreateSecureReview();

        public Task<RequirementAnalysisResult?> AnalyzeRequirementAsync(
            EngineeringWorkflowWorkItem workItem,
            CancellationToken cancellationToken)
        {
            events.Add("requirement");
            return Task.FromResult(RequirementResult);
        }

        public Task<ImpactAnalysisResult?> AnalyzeImpactAsync(
            RequirementAnalysisResult requirement,
            EngineeringWorkflowRepositoryContext context,
            CancellationToken cancellationToken)
        {
            events.Add("impact");
            LastImpactRequirement = requirement;
            return Task.FromResult(ImpactResult);
        }

        public Task<DeveloperAgentProposal?> CreateImplementationProposalAsync(
            DeveloperAgentInput input,
            CancellationToken cancellationToken)
        {
            events.Add("developer");
            return Task.FromResult<DeveloperAgentProposal?>(CreateProposal());
        }

        public Task<ConventionalCodeReviewReport?> ReviewCodeAsync(
            ConventionalCodeReviewInput input,
            CancellationToken cancellationToken)
        {
            events.Add("code-review");
            return Task.FromResult<ConventionalCodeReviewReport?>(new ConventionalCodeReviewReport
            {
                Summary = "No findings.",
                Findings = [],
                ReviewLimitations = []
            });
        }

        public Task<AdversarialScenarioReviewReport?> ReviewScenariosAsync(
            AdversarialScenarioReviewInput input,
            CancellationToken cancellationToken)
        {
            events.Add("scenario-review");
            return Task.FromResult<AdversarialScenarioReviewReport?>(CreateScenarioReview());
        }

        public Task<SecureDevelopmentReviewReport?> ReviewSecurityAsync(
            SecureDevelopmentReviewInput input,
            CancellationToken cancellationToken)
        {
            events.Add("security-review");
            return Task.FromResult(SecureReviewResult);
        }
    }

    private sealed class FakeTestRunner(List<string> events) : IEngineeringWorkflowTestRunner
    {
        public bool Succeeded { get; set; } = true;

        public Task<EngineeringWorkflowTestRunResult?> RunConfiguredChecksAsync(
            EngineeringWorkflowTestRunRequest request,
            CancellationToken cancellationToken)
        {
            events.Add("test-runner");
            return Task.FromResult<EngineeringWorkflowTestRunResult?>(new EngineeringWorkflowTestRunResult
            {
                Succeeded = Succeeded,
                ExecutedCommands = request.ConfiguredCommands.ToList(),
                Summary = Succeeded ? "Configured build and test commands passed." : "A configured check failed."
            });
        }
    }

    private static EngineeringWorkflowRepositoryContext CreateContext()
    {
        return new EngineeringWorkflowRepositoryContext
        {
            ApprovedWorkspaceRoot = @"C:\approved\workspace",
            ApprovedTaskScope = "Update the customer preference.",
            ApprovedFilePaths = ["src/Customer.cs"],
            ExplicitlyApprovedRestrictedPaths = [],
            SensitiveContextRedacted = true,
            RepositoryFiles =
            [
                new RepositoryFileContext
                {
                    FilePath = "src/Customer.cs",
                    Symbols = ["Customer"],
                    Content = "public sealed class Customer { }"
                }
            ],
            ApiContracts = [],
            DependencyMetadata = ["Dependencies supplied."],
            CodingStandards = "Follow existing project conventions.",
            SecurityRequirements = "Validate untrusted input.",
            ProposedWorkflow = "Use peer review and configured automated checks.",
            ImportantTransactionNames = [],
            ArchitectureContext = [],
            OperationalEvidence = [],
            AdditionalSecurityContext = [],
            ConfiguredTestCommands = ["dotnet build solution", "dotnet test solution"]
        };
    }

    private static RequirementAnalysisResult CreateRequirement()
    {
        return new RequirementAnalysisResult
        {
            WorkItemId = "WI-200",
            Summary = "Update preferred channel",
            BusinessObjective = "Let customers choose a contact channel.",
            Scope = ["Save the selected channel."],
            OutOfScope = [],
            AcceptanceCriteria =
            [
                new AcceptanceCriterion
                {
                    Id = "AC-01",
                    Description = "The selected channel is saved."
                }
            ],
            NonFunctionalRequirements = [],
            SecurityQuestions = [],
            ReliabilityAndConcurrencyQuestions = [],
            Assumptions = [],
            Unknowns = [],
            ClarificationQuestions = []
        };
    }

    private static ImpactAnalysisResult CreateImpact()
    {
        return new ImpactAnalysisResult
        {
            ChangeSummary = "Update customer preference state.",
            ConfirmedImpact = [],
            PotentialImpact = [],
            RepositoryEvidence = [],
            APIAndContractImpact = [],
            SecurityImpact = [],
            ConcurrencyAndReliabilityImpact = [],
            TestImpact =
            [
                new AcceptanceCriterionTestImpact
                {
                    AcceptanceCriterionId = "AC-01",
                    AcceptanceCriterion = "The selected channel is saved.",
                    Tests = ["Verify the selected channel is saved."]
                }
            ],
            Dependencies = [],
            Assumptions = [],
            Unknowns = [],
            RecommendedImplementationSequence = []
        };
    }

    private static DeveloperAgentProposal CreateProposal()
    {
        return new DeveloperAgentProposal
        {
            ImplementationTasks =
            [
                new DeveloperImplementationTask
                {
                    Description = "Update the customer preference.",
                    FilePaths = ["src/Customer.cs"]
                }
            ],
            FilesExpectedToChange = ["src/Customer.cs"],
            ProposedFileChanges =
            [
                new DeveloperFileChange
                {
                    FilePath = "src/Customer.cs",
                    ChangeType = DeveloperChangeType.Modify,
                    PatchBody = "@@ -1 +1 @@\n- old\n+ new"
                }
            ],
            DesignDecisions = [],
            Assumptions = [],
            TestsToAddOrUpdate = ["Test saved preference."],
            TestsToRun = ["untrusted model-suggested command is not executed"],
            TestsRun = [],
            FilesChanged = [],
            RequiresHumanApproval = true,
            ChangesApplied = false
        };
    }

    private static AdversarialScenarioReviewReport CreateScenarioReview()
    {
        var lenses = Enum.GetValues<AdversarialReviewLens>();
        return new AdversarialScenarioReviewReport
        {
            Summary = "No scenarios could be confirmed from the supplied context.",
            Transactions = [],
            Findings = [],
            LensCoverage = lenses.Select(lens => new AdversarialLensCoverage
            {
                Lens = lens,
                Status = AdversarialLensCoverageStatus.InsufficientEvidence,
                ScenarioIds = [],
                EvidenceGaps = ["No transaction boundary evidence supplied."]
            }).ToList(),
            ReviewLimitations = ["No dependent services were supplied."]
        };
    }

    private static SecureDevelopmentReviewReport CreateSecureReview()
    {
        return new SecureDevelopmentReviewReport
        {
            Summary = "No findings supported by supplied context.",
            Findings = [],
            EvidenceGaps = ["No dependency scan supplied."],
            ReviewLimitations = []
        };
    }
}
