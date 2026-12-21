using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Investec.AgenticSdlc.Agents;

namespace Investec.AgenticSdlc.Application;

public interface IWorkItemProvider
{
    Task<EngineeringWorkflowWorkItem?> GetByIdAsync(
        string workItemId,
        CancellationToken cancellationToken);
}

public interface IEngineeringWorkflowContextProvider
{
    Task<EngineeringWorkflowRepositoryContext?> GetContextAsync(
        EngineeringWorkflowWorkItem workItem,
        CancellationToken cancellationToken);
}

public interface IEngineeringWorkflowAgentInvoker
{
    Task<RequirementAnalysisResult?> AnalyzeRequirementAsync(
        EngineeringWorkflowWorkItem workItem,
        CancellationToken cancellationToken);

    Task<ImpactAnalysisResult?> AnalyzeImpactAsync(
        RequirementAnalysisResult requirement,
        EngineeringWorkflowRepositoryContext context,
        CancellationToken cancellationToken);

    Task<DeveloperAgentProposal?> CreateImplementationProposalAsync(
        DeveloperAgentInput input,
        CancellationToken cancellationToken);

    Task<ConventionalCodeReviewReport?> ReviewCodeAsync(
        ConventionalCodeReviewInput input,
        CancellationToken cancellationToken);

    Task<AdversarialScenarioReviewReport?> ReviewScenariosAsync(
        AdversarialScenarioReviewInput input,
        CancellationToken cancellationToken);

    Task<SecureDevelopmentReviewReport?> ReviewSecurityAsync(
        SecureDevelopmentReviewInput input,
        CancellationToken cancellationToken);
}

public interface IEngineeringWorkflowTestRunner
{
    Task<EngineeringWorkflowTestRunResult?> RunConfiguredChecksAsync(
        EngineeringWorkflowTestRunRequest request,
        CancellationToken cancellationToken);
}

public interface IRequirementAnalysisOutputStore
{
    Task<string> SaveAsync(
        Guid sessionId,
        EngineeringWorkflowWorkItem workItem,
        RequirementAnalysisResult result,
        CancellationToken cancellationToken);
}

public interface IWorkflowSessionArtifactStore
{
    string SaveRequirementToImpactHandoff(RequirementToImpactHandoff handoff);
    RequirementToImpactHandoff ReadRequirementToImpactHandoff(string path);
    string SaveAgentHandoff<T>(Guid sessionId, string workItemId, string fromAgent, string toAgent, T payload);
    T ReadAgentHandoff<T>(string path);
    string SaveAgentOutput<T>(Guid sessionId, string workItemId, string agentName, T result);
    string SaveImpactOutput(Guid sessionId, string workItemId, ImpactAnalysisResult result);
    string GetAgentLoopPath(Guid sessionId);
    void AppendAgentLoopEvent(Guid sessionId, WorkflowActivityEvent activity);
}

public sealed record RequirementToImpactHandoff(
    int SchemaVersion,
    Guid SessionId,
    string WorkItemId,
    DateTimeOffset CreatedAtUtc,
    string FromAgent,
    string ToAgent,
    string RequirementOutputPath,
    RequirementAnalysisResult RequirementAnalysis);

public sealed record WorkflowActivityEvent(DateTimeOffset Timestamp, string Stage, string Message, long? ElapsedMilliseconds = null);

public sealed class InMemoryRequirementAnalysisOutputStore : IRequirementAnalysisOutputStore
{
    public Task<string> SaveAsync(Guid sessionId, EngineeringWorkflowWorkItem workItem, RequirementAnalysisResult result, CancellationToken cancellationToken)
        => Task.FromResult("In-memory only (no local file store configured).");
}

public sealed class InMemoryWorkflowSessionArtifactStore : IWorkflowSessionArtifactStore
{
    private static readonly JsonSerializerOptions InMemoryJsonOptions = new() { WriteIndented = true };
    private readonly ConcurrentDictionary<string, RequirementToImpactHandoff> _handoffs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _agentHandoffs = new(StringComparer.Ordinal);
    public string SaveRequirementToImpactHandoff(RequirementToImpactHandoff handoff)
    {
        var path = $"In-memory handoff for session {handoff.SessionId:N}";
        _handoffs[path] = handoff;
        return path;
    }
    public RequirementToImpactHandoff ReadRequirementToImpactHandoff(string path)
        => _handoffs.TryGetValue(path, out var handoff) ? handoff : throw new FileNotFoundException("The requirement-to-impact handoff is missing.", path);
    public string SaveAgentHandoff<T>(Guid sessionId, string workItemId, string fromAgent, string toAgent, T payload)
    {
        var path = $"In-memory {fromAgent} to {toAgent} handoff for session {sessionId:N}";
        _agentHandoffs[path] = JsonSerializer.Serialize(payload, InMemoryJsonOptions);
        return path;
    }
    public T ReadAgentHandoff<T>(string path)
        => _agentHandoffs.TryGetValue(path, out var json)
            ? JsonSerializer.Deserialize<T>(json, InMemoryJsonOptions) ?? throw new InvalidDataException("The in-memory handoff payload is empty.")
            : throw new FileNotFoundException("The agent handoff is missing.", path);
    public string SaveAgentOutput<T>(Guid sessionId, string workItemId, string agentName, T result)
        => $"In-memory {agentName} output for session {sessionId:N}";
    public string SaveImpactOutput(Guid sessionId, string workItemId, ImpactAnalysisResult result)
        => $"In-memory Impact Analysis output for session {sessionId:N}";
    public string GetAgentLoopPath(Guid sessionId) => $"In-memory agent loop for session {sessionId:N}";
    public void AppendAgentLoopEvent(Guid sessionId, WorkflowActivityEvent activity) { }
}

public sealed class FoundryEngineeringWorkflowAgentInvoker : IEngineeringWorkflowAgentInvoker
{
    private readonly RequirementAnalysisAgent _requirementAgent;
    private readonly ImpactAnalysisAgent _impactAgent;
    private readonly DeveloperAgent _developerAgent;
    private readonly ConventionalCodeReviewAgent _codeReviewAgent;
    private readonly AdversarialScenarioReviewer _scenarioReviewer;
    private readonly SecureDevelopmentReviewAgent _securityReviewer;

    public FoundryEngineeringWorkflowAgentInvoker()
        : this(
            new RequirementAnalysisAgent(),
            new ImpactAnalysisAgent(),
            new DeveloperAgent(),
            new ConventionalCodeReviewAgent(),
            new AdversarialScenarioReviewer(),
            new SecureDevelopmentReviewAgent())
    {
    }

    public FoundryEngineeringWorkflowAgentInvoker(
        RequirementAnalysisAgent requirementAgent,
        ImpactAnalysisAgent impactAgent,
        DeveloperAgent developerAgent,
        ConventionalCodeReviewAgent codeReviewAgent,
        AdversarialScenarioReviewer scenarioReviewer,
        SecureDevelopmentReviewAgent securityReviewer)
    {
        _requirementAgent = requirementAgent ?? throw new ArgumentNullException(nameof(requirementAgent));
        _impactAgent = impactAgent ?? throw new ArgumentNullException(nameof(impactAgent));
        _developerAgent = developerAgent ?? throw new ArgumentNullException(nameof(developerAgent));
        _codeReviewAgent = codeReviewAgent ?? throw new ArgumentNullException(nameof(codeReviewAgent));
        _scenarioReviewer = scenarioReviewer ?? throw new ArgumentNullException(nameof(scenarioReviewer));
        _securityReviewer = securityReviewer ?? throw new ArgumentNullException(nameof(securityReviewer));
    }

    public async Task<RequirementAnalysisResult?> AnalyzeRequirementAsync(
        EngineeringWorkflowWorkItem workItem,
        CancellationToken cancellationToken)
    {
        return await _requirementAgent.AnalyzeAsync(
            workItem.WorkItemId,
            workItem.Content,
            cancellationToken);
    }

    public async Task<ImpactAnalysisResult?> AnalyzeImpactAsync(
        RequirementAnalysisResult requirement,
        EngineeringWorkflowRepositoryContext context,
        CancellationToken cancellationToken)
    {
        return await _impactAgent.AnalyzeAsync(
            requirement,
            context.RepositoryFiles,
            context.ApiContracts,
            context.DependencyMetadata,
            cancellationToken);
    }

    public async Task<DeveloperAgentProposal?> CreateImplementationProposalAsync(
        DeveloperAgentInput input,
        CancellationToken cancellationToken)
    {
        return await _developerAgent.CreateProposalAsync(input, cancellationToken);
    }

    public async Task<ConventionalCodeReviewReport?> ReviewCodeAsync(
        ConventionalCodeReviewInput input,
        CancellationToken cancellationToken)
    {
        return await _codeReviewAgent.ReviewAsync(input, cancellationToken);
    }

    public async Task<AdversarialScenarioReviewReport?> ReviewScenariosAsync(
        AdversarialScenarioReviewInput input,
        CancellationToken cancellationToken)
    {
        return await _scenarioReviewer.ReviewAsync(input, cancellationToken);
    }

    public async Task<SecureDevelopmentReviewReport?> ReviewSecurityAsync(
        SecureDevelopmentReviewInput input,
        CancellationToken cancellationToken)
    {
        return await _securityReviewer.ReviewAsync(input, cancellationToken);
    }
}

public sealed class EngineeringWorkflowService
{
    private static readonly JsonSerializerOptions ValidationJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private static readonly EngineeringWorkflowActor WorkflowAgent = new()
    {
        ActorId = "EngineeringWorkflowService",
        ActorType = EngineeringWorkflowActorType.Agent
    };

    private static readonly EngineeringWorkflowActor WorkflowSystem = new()
    {
        ActorId = "EngineeringWorkflowService",
        ActorType = EngineeringWorkflowActorType.System
    };

    private readonly IWorkItemProvider _workItemProvider;
    private readonly IEngineeringWorkflowContextProvider _contextProvider;
    private readonly IEngineeringWorkflowAgentInvoker _agents;
    private readonly IEngineeringWorkflowTestRunner _testRunner;
    private readonly EngineeringWorkflowStateMachine _stateMachine;
    private readonly IRequirementAnalysisOutputStore _outputStore;
    private readonly IWorkflowSessionArtifactStore _sessionArtifacts;
    private readonly ConcurrentDictionary<Guid, WorkflowPreparation> _preparations = new();
    private readonly ConcurrentDictionary<Guid, RequirementExecutionResult> _requirementResults = new();
    private readonly ConcurrentDictionary<Guid, ImpactExecutionResult> _impactResults = new();
    private readonly ConcurrentDictionary<Guid, EngineeringWorkflowCompletionResult> _continuationResults = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, string>> _artifactPaths = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<WorkflowActivityEvent>> _activityLogs = new();
    private readonly ConcurrentDictionary<Guid, byte> _impactRunsInProgress = new();
    private readonly ConcurrentDictionary<Guid, byte> _continuationsInProgress = new();
    private readonly object _continuationSync = new();

    public EngineeringWorkflowService(
        IWorkItemProvider workItemProvider,
        IEngineeringWorkflowContextProvider contextProvider,
        IEngineeringWorkflowAgentInvoker agents,
        IEngineeringWorkflowTestRunner testRunner,
        EngineeringWorkflowStateMachine stateMachine,
        IRequirementAnalysisOutputStore? outputStore = null,
        IWorkflowSessionArtifactStore? sessionArtifacts = null)
    {
        _workItemProvider = workItemProvider ?? throw new ArgumentNullException(nameof(workItemProvider));
        _contextProvider = contextProvider ?? throw new ArgumentNullException(nameof(contextProvider));
        _agents = agents ?? throw new ArgumentNullException(nameof(agents));
        _testRunner = testRunner ?? throw new ArgumentNullException(nameof(testRunner));
        _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
        _outputStore = outputStore ?? new InMemoryRequirementAnalysisOutputStore();
        _sessionArtifacts = sessionArtifacts ?? new InMemoryWorkflowSessionArtifactStore();
    }

    public EngineeringWorkflowInstance GetWorkflow(Guid workflowInstanceId)
    {
        return _stateMachine.GetWorkflow(workflowInstanceId);
    }

    public RequirementExecutionResult? GetRequirementResult(Guid workflowInstanceId)
        => _requirementResults.TryGetValue(workflowInstanceId, out var result) ? result : null;

    public ImpactExecutionResult? GetImpactResult(Guid workflowInstanceId)
        => _impactResults.TryGetValue(workflowInstanceId, out var result) ? result : null;

    public EngineeringWorkflowCompletionResult? GetContinuationResult(Guid workflowInstanceId)
        => _continuationResults.TryGetValue(workflowInstanceId, out var result) ? result : null;

    public IReadOnlyDictionary<string, string> GetArtifactPaths(Guid workflowInstanceId)
        => _artifactPaths.TryGetValue(workflowInstanceId, out var paths)
            ? new Dictionary<string, string>(paths, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

    private void SetArtifactPath(Guid workflowInstanceId, string key, string path)
        => _artifactPaths.GetOrAdd(workflowInstanceId, _ => new ConcurrentDictionary<string, string>(StringComparer.Ordinal))[key] = path;

    public IReadOnlyList<WorkflowActivityEvent> GetActivityLog(Guid workflowInstanceId)
        => _activityLogs.TryGetValue(workflowInstanceId, out var log) ? log.ToArray() : [];

    private ConcurrentQueue<WorkflowActivityEvent> GetOrCreateActivityLog(Guid workflowInstanceId)
        => _activityLogs.GetOrAdd(workflowInstanceId, _ => new ConcurrentQueue<WorkflowActivityEvent>());

    public async Task<EngineeringWorkflowPreparationResult> StartAsync(
        string workItemId,
        CancellationToken cancellationToken = default)
        => await StartAsync(workItemId, null, cancellationToken);

    public async Task<EngineeringWorkflowPreparationResult> StartAsync(
        string workItemId,
        Guid? workflowInstanceId,
        CancellationToken cancellationToken = default)
        => await StartAsyncCore(workItemId, null, workflowInstanceId, cancellationToken);

    public async Task<EngineeringWorkflowPreparationResult> StartAsync(
        EngineeringWorkflowWorkItem reviewedWorkItem,
        Guid? workflowInstanceId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reviewedWorkItem);
        return await StartAsyncCore(reviewedWorkItem.WorkItemId, reviewedWorkItem, workflowInstanceId, cancellationToken);
    }

    private async Task<EngineeringWorkflowPreparationResult> StartAsyncCore(
        string workItemId,
        EngineeringWorkflowWorkItem? reviewedWorkItem,
        Guid? workflowInstanceId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workItemId);
        var workflow = _stateMachine.CreateWorkflow(workItemId, workflowInstanceId);
        var activityLog = _activityLogs.GetOrAdd(workflow.InstanceId, _ => new ConcurrentQueue<WorkflowActivityEvent>());
        Log(workflow.InstanceId, activityLog, "Orchestrator", "Requirement Analysis session started.");
        var step = "work item retrieval";

        try
        {
            var workItemStarted = Stopwatch.GetTimestamp();
            Log(workflow.InstanceId, activityLog, "Azure DevOps", reviewedWorkItem is null
                ? $"Fetching work item #{workItemId} from the configured project."
                : $"Using the work item #{workItemId} already fetched and shown for user confirmation.");
            var workItem = RequireResult(
                reviewedWorkItem ?? await _workItemProvider.GetByIdAsync(workItemId, cancellationToken),
                "The work item provider returned no work item.");
            ValidateWorkItem(workItem, workItemId);
            Log(workflow.InstanceId, activityLog, "Azure DevOps", $"Fetched '{workItem.Title}' ({workItem.Type}, {workItem.State}); assignee: {workItem.AssignedToOrUnassigned}.",
                (long)Stopwatch.GetElapsedTime(workItemStarted).TotalMilliseconds);

            step = "requirement analysis";
            var agentStarted = Stopwatch.GetTimestamp();
            Log(workflow.InstanceId, activityLog, "Requirement Analysis", "Agent started. Preparing a redacted input from the fetched work item fields.");
            Log(workflow.InstanceId, activityLog, "Requirement Analysis", "Input includes the title, type, state, description, and acceptance criteria. No source files are read or processed in this phase.");
            Log(workflow.InstanceId, activityLog, "Azure AI Foundry", $"Sending the work item input to deployment '{Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT_NAME") ?? "configured deployment"}'. Waiting for the agent response.");
            var requirement = RequireResult(
                await _agents.AnalyzeRequirementAsync(workItem, cancellationToken),
                "Requirement analysis returned no result.");
            Log(workflow.InstanceId, activityLog, "Requirement Analysis", "Response received. Validating its structure and confirming it refers to the requested work item.",
                (long)Stopwatch.GetElapsedTime(agentStarted).TotalMilliseconds);
            requirement = RequirementAnalysisAgent.ParseAndValidate(
                SerializeForValidation(requirement),
                workItemId);
            var saveStarted = Stopwatch.GetTimestamp();
            var outputPath = await _outputStore.SaveAsync(workflow.InstanceId, workItem, requirement, cancellationToken);
            SetArtifactPath(workflow.InstanceId, "Requirement Analysis output", outputPath);
            Log(workflow.InstanceId, activityLog, "Output", $"Validated requirement result saved to {outputPath}.",
                (long)Stopwatch.GetElapsedTime(saveStarted).TotalMilliseconds);
            _requirementResults[workflow.InstanceId] = new RequirementExecutionResult(workItem, requirement, outputPath);
            workflow = _stateMachine.Transition(
                workflow.InstanceId,
                EngineeringWorkflowState.RequirementAnalysed,
                WorkflowAgent,
                "Requirement analysis completed and validated.");
            workflow = _stateMachine.Transition(
                workflow.InstanceId,
                EngineeringWorkflowState.AwaitingRequirementReview,
                WorkflowAgent,
                "Requirement analysis is complete. Review the structured result before adding the next agent.");

            return new EngineeringWorkflowPreparationResult(workflow, workItem, requirement, null);
        }
        catch (Exception failure)
        {
            Log(workflow.InstanceId, activityLog, step, $"Failed: {failure.Message}");
            MarkFailed(workflow.InstanceId, step, failure);
            throw;
        }
    }

    private void Log(Guid sessionId, ConcurrentQueue<WorkflowActivityEvent> log, string stage, string message, long? elapsedMilliseconds = null)
    {
        var activity = new WorkflowActivityEvent(DateTimeOffset.UtcNow, stage, message, elapsedMilliseconds);
        log.Enqueue(activity);
        _sessionArtifacts.AppendAgentLoopEvent(sessionId, activity);
    }

    public async Task<ImpactExecutionResult> StartImpactAnalysisAsync(
        Guid workflowInstanceId,
        CancellationToken cancellationToken = default)
    {
        if (!_impactRunsInProgress.TryAdd(workflowInstanceId, 0))
            throw new InvalidOperationException("Impact Analysis is already running for this session.");

        var workflow = _stateMachine.GetWorkflow(workflowInstanceId);
        if (workflow.CurrentState is not (EngineeringWorkflowState.AwaitingRequirementReview
            or EngineeringWorkflowState.ImpactAnalysisFailed))
        {
            _impactRunsInProgress.TryRemove(workflowInstanceId, out _);
            throw new InvalidOperationException("Complete Requirement Analysis and review its output before starting Impact Analysis.");
        }

        if (!_requirementResults.TryGetValue(workflowInstanceId, out var requirementResult))
        {
            _impactRunsInProgress.TryRemove(workflowInstanceId, out _);
            throw new InvalidOperationException("The Requirement Analysis result is not available for this session.");
        }

        var activityLog = _activityLogs.GetOrAdd(workflowInstanceId, _ => new ConcurrentQueue<WorkflowActivityEvent>());
        var step = "repository context retrieval";
        try
        {
            _stateMachine.Transition(workflowInstanceId, EngineeringWorkflowState.ImpactAnalysisInProgress,
                WorkflowAgent, "The user started Impact Analysis from the reviewed Requirement Analysis result.");
            Log(workflowInstanceId, activityLog, "Impact Analysis", "Starting the Impact Agent after the user confirmed the Requirement Analysis handoff.");
            Log(workflowInstanceId, activityLog, "Repository context", "Reading the approved local source context for Impact Analysis.");
            var contextStarted = Stopwatch.GetTimestamp();
            var context = RequireResult(
                await _contextProvider.GetContextAsync(requirementResult.WorkItem, cancellationToken),
                "The repository context provider returned no context.");
            ValidateRepositoryContext(context);
            Log(workflowInstanceId, activityLog, "Repository context",
                $"Prepared {context.RepositoryFiles.Count} source files, {context.ApiContracts.Count} API/contract entries, and {context.DependencyMetadata.Count} dependency entries for analysis.",
                (long)Stopwatch.GetElapsedTime(contextStarted).TotalMilliseconds);
            foreach (var file in context.RepositoryFiles)
                Log(workflowInstanceId, activityLog, "Repository file", $"Included {file.FilePath} ({file.Content.Length} characters, {file.Symbols.Count} symbols).");

            step = "requirement-to-impact handoff";
            var handoff = new RequirementToImpactHandoff(
                SchemaVersion: 1,
                SessionId: workflowInstanceId,
                WorkItemId: requirementResult.WorkItem.WorkItemId,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                FromAgent: "Requirement Analysis",
                ToAgent: "Impact Analysis",
                RequirementOutputPath: requirementResult.OutputPath,
                RequirementAnalysis: requirementResult.Requirement);
            var handoffPath = _sessionArtifacts.SaveRequirementToImpactHandoff(handoff);
            SetArtifactPath(workflowInstanceId, "Requirement → Impact handoff", handoffPath);
            Log(workflowInstanceId, activityLog, "Agent handoff", $"Saved Requirement Analysis → Impact Analysis handoff to {handoffPath}.");

            // Read the persisted artifact back and use that exact payload as the next agent's requirement input.
            var persistedHandoff = _sessionArtifacts.ReadRequirementToImpactHandoff(handoffPath);
            if (persistedHandoff.SessionId != workflowInstanceId
                || !string.Equals(persistedHandoff.WorkItemId, requirementResult.WorkItem.WorkItemId, StringComparison.Ordinal)
                || !string.Equals(persistedHandoff.FromAgent, "Requirement Analysis", StringComparison.Ordinal)
                || !string.Equals(persistedHandoff.ToAgent, "Impact Analysis", StringComparison.Ordinal))
                throw new InvalidDataException("The persisted agent handoff does not match this session.");

            var handoffRequirement = RequirementAnalysisAgent.ParseAndValidate(
                SerializeForValidation(persistedHandoff.RequirementAnalysis), persistedHandoff.WorkItemId);
            Log(workflowInstanceId, activityLog, "Agent handoff", "Reloaded and validated the requirement JSON from the handoff file. This persisted payload will be passed to the Impact Agent.");

            step = "impact analysis";
            var agentStarted = Stopwatch.GetTimestamp();
            Log(workflowInstanceId, activityLog, "Impact Analysis", "Agent started. Analyzing the handoff against repository files, API contracts, and dependencies.");
            Log(workflowInstanceId, activityLog, "Azure AI Foundry", $"Sending the handoff to deployment '{Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT_NAME") ?? "configured deployment"}'. Waiting for the Impact Agent response.");
            var impact = RequireResult(
                await _agents.AnalyzeImpactAsync(handoffRequirement, context, cancellationToken),
                "Impact Analysis returned no result.");
            Log(workflowInstanceId, activityLog, "Impact Analysis", "Response received. Validating evidence, impacts, and acceptance-criteria coverage.",
                (long)Stopwatch.GetElapsedTime(agentStarted).TotalMilliseconds);
            impact = ImpactAnalysisAgent.ParseAndValidate(
                SerializeForValidation(impact), handoffRequirement, context.RepositoryFiles, context.DependencyMetadata);

            var outputPath = _sessionArtifacts.SaveImpactOutput(workflowInstanceId, workflow.WorkItemId, impact);
            SetArtifactPath(workflowInstanceId, "Impact Analysis output", outputPath);
            Log(workflowInstanceId, activityLog, "Output", $"Validated Impact Analysis result saved to {outputPath}.");
            var loopPath = _sessionArtifacts.GetAgentLoopPath(workflowInstanceId);
            _stateMachine.Transition(workflowInstanceId, EngineeringWorkflowState.ImpactAnalysed,
                WorkflowAgent, "Impact Analysis completed from the persisted Requirement Analysis handoff.");
            _stateMachine.Transition(workflowInstanceId, EngineeringWorkflowState.AwaitingSpecificationApproval,
                WorkflowAgent, "Impact Analysis is complete. Review both agent outputs and the handoff artifacts.");

            var result = new ImpactExecutionResult(requirementResult, impact, handoffPath, outputPath, loopPath, context);
            _impactResults[workflowInstanceId] = result;
            _preparations[workflowInstanceId] = new WorkflowPreparation(
                requirementResult.WorkItem, requirementResult.Requirement, impact, context);
            Log(workflowInstanceId, activityLog, "Orchestrator", "Two-agent session is ready for human review.");
            return result;
        }
        catch (Exception failure)
        {
            Log(workflowInstanceId, activityLog, step, $"Failed: {failure.Message}");
            var currentState = _stateMachine.GetWorkflow(workflowInstanceId).CurrentState;
            if (currentState == EngineeringWorkflowState.ImpactAnalysisInProgress)
            {
                _stateMachine.Transition(workflowInstanceId, EngineeringWorkflowState.ImpactAnalysisFailed,
                    WorkflowSystem, $"Impact Analysis failed ({failure.GetType().Name}): {failure.Message}");
                Log(workflowInstanceId, activityLog, "Orchestrator", "Impact Analysis can be retried. The saved Requirement Analysis result and handoff are preserved.");
            }
            else
            {
                MarkFailed(workflowInstanceId, step, failure);
            }
            throw;
        }
        finally
        {
            _impactRunsInProgress.TryRemove(workflowInstanceId, out _);
        }
    }

    public EngineeringWorkflowInstance RecordSpecificationApproval(
        Guid workflowInstanceId,
        EngineeringWorkflowActor humanActor,
        string reason)
    {
        return _stateMachine.ApproveSpecification(workflowInstanceId, humanActor, reason);
    }

    public EngineeringWorkflowInstance RecordHumanRejection(
        Guid workflowInstanceId,
        EngineeringWorkflowActor humanActor,
        string reason)
    {
        lock (_continuationSync)
        {
            if (_continuationsInProgress.ContainsKey(workflowInstanceId))
            {
                throw new InvalidOperationException("Cannot reject a workflow while its approved continuation is running.");
            }

            var workflow = _stateMachine.Reject(workflowInstanceId, humanActor, reason);
            _preparations.TryRemove(workflowInstanceId, out _);
            return workflow;
        }
    }

    public EngineeringWorkflowInstance RecordDeliveryApproval(
        Guid workflowInstanceId,
        EngineeringWorkflowActor humanActor,
        string reason)
    {
        return _stateMachine.ApproveDelivery(workflowInstanceId, humanActor, reason);
    }

    public async Task<EngineeringWorkflowCompletionResult> ContinueAfterSpecificationApprovalAsync(
        Guid workflowInstanceId,
        CancellationToken cancellationToken = default)
    {
        EngineeringWorkflowInstance workflow;
        lock (_continuationSync)
        {
            workflow = _stateMachine.GetWorkflow(workflowInstanceId);
            if (workflow.CurrentState != EngineeringWorkflowState.ApprovedForImplementation
                || !workflow.TransitionHistory.Any(transition =>
                    transition.PreviousState == EngineeringWorkflowState.AwaitingSpecificationApproval
                    && transition.NewState == EngineeringWorkflowState.ApprovedForImplementation
                    && transition.ActorType == EngineeringWorkflowActorType.Human))
            {
                throw new InvalidOperationException(
                    "The workflow must have a recorded human specification approval before implementation.");
            }

            if (!_continuationsInProgress.TryAdd(workflowInstanceId, 0))
            {
                throw new InvalidOperationException("Workflow continuation is already in progress.");
            }
        }

        var step = "implementation proposal";
        try
        {
            if (!_preparations.TryGetValue(workflowInstanceId, out var preparation))
            {
                throw new InvalidOperationException(
                    "The approved workflow has no in-memory preparation results to continue.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var developerInput = CreateDeveloperInput(preparation);
            var developerHandoffPath = _sessionArtifacts.SaveAgentHandoff(
                workflowInstanceId, workflow.WorkItemId, "Impact Analysis", "Developer", developerInput);
            SetArtifactPath(workflowInstanceId, "Impact → Developer handoff", developerHandoffPath);
            developerInput = _sessionArtifacts.ReadAgentHandoff<DeveloperAgentInput>(developerHandoffPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Agent handoff",
                $"Reloaded the persisted Impact → Developer handoff from {developerHandoffPath}.");
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Developer",
                "Agent started from the reviewed requirement, impact analysis, and approved repository context.");
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Azure AI Foundry",
                "Sending the persisted handoff to the Developer Agent.");
            var proposal = RequireResult(
                await _agents.CreateImplementationProposalAsync(developerInput, cancellationToken),
                "Developer agent returned no implementation proposal.");
            proposal = DeveloperAgent.ParseAndValidate(
                SerializeForValidation(proposal),
                developerInput);
            if (proposal.ProposedFileChanges.Count == 0)
            {
                throw new InvalidDataException("Developer agent returned an empty implementation proposal.");
            }

            var developerOutputPath = _sessionArtifacts.SaveAgentOutput(
                workflowInstanceId, workflow.WorkItemId, "Developer", proposal);
            SetArtifactPath(workflowInstanceId, "Developer output", developerOutputPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Output",
                $"Validated Developer proposal saved to {developerOutputPath}.");

            workflow = _stateMachine.Transition(
                workflowInstanceId,
                EngineeringWorkflowState.ImplementationProposed,
                WorkflowAgent,
                "Bounded implementation proposal completed and validated.");

            step = "conventional code review";
            var codeReviewInput = CreateCodeReviewInput(preparation, proposal);
            var codeReviewHandoffPath = _sessionArtifacts.SaveAgentHandoff(
                workflowInstanceId, workflow.WorkItemId, "Developer", "Code Review", codeReviewInput);
            SetArtifactPath(workflowInstanceId, "Developer → Code Review handoff", codeReviewHandoffPath);
            codeReviewInput = _sessionArtifacts.ReadAgentHandoff<ConventionalCodeReviewInput>(codeReviewHandoffPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Agent handoff",
                $"Reloaded the persisted Developer → Code Review handoff from {codeReviewHandoffPath}.");
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Code Review",
                "Agent started to review the proposed diff and related source files.");
            var codeReview = RequireResult(
                await _agents.ReviewCodeAsync(codeReviewInput, cancellationToken),
                "Conventional code review returned no result.");
            codeReview = ConventionalCodeReviewAgent.ParseAndValidate(
                SerializeForValidation(codeReview),
                codeReviewInput);
            if (codeReview.Summary.StartsWith("DEMO FALLBACK", StringComparison.Ordinal))
            {
                Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Code Review",
                    "Foundry output did not pass the demo schema or evidence checks; a clearly labeled synthetic demo report is being saved.");
            }

            var codeReviewOutputPath = _sessionArtifacts.SaveAgentOutput(
                workflowInstanceId, workflow.WorkItemId, "code-review", codeReview);
            SetArtifactPath(workflowInstanceId, "Code Review output", codeReviewOutputPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Output",
                $"Validated Code Review report saved to {codeReviewOutputPath}.");

            step = "adversarial scenario review";
            var scenarioInput = CreateScenarioReviewInput(preparation, proposal);
            var scenarioHandoffPath = _sessionArtifacts.SaveAgentHandoff(
                workflowInstanceId, workflow.WorkItemId, "Developer", "Adversarial Review", scenarioInput);
            SetArtifactPath(workflowInstanceId, "Developer → Adversarial Review handoff", scenarioHandoffPath);
            scenarioInput = _sessionArtifacts.ReadAgentHandoff<AdversarialScenarioReviewInput>(scenarioHandoffPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Agent handoff",
                $"Reloaded the persisted Developer → Adversarial Review handoff from {scenarioHandoffPath}.");
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Adversarial Review",
                "Agent started to examine races, failures, retries, and edge cases.");
            var scenarioReview = RequireResult(
                await _agents.ReviewScenariosAsync(scenarioInput, cancellationToken),
                "Adversarial scenario review returned no result.");
            scenarioReview = AdversarialScenarioReviewer.ParseAndValidate(
                SerializeForValidation(scenarioReview),
                scenarioInput);
            if (scenarioReview.Summary.StartsWith("DEMO FALLBACK", StringComparison.Ordinal))
            {
                Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Adversarial Review",
                    "Foundry output did not pass the demo schema or evidence checks; a clearly labeled synthetic demo report is being saved.");
            }

            var scenarioOutputPath = _sessionArtifacts.SaveAgentOutput(
                workflowInstanceId, workflow.WorkItemId, "adversarial-review", scenarioReview);
            SetArtifactPath(workflowInstanceId, "Adversarial Review output", scenarioOutputPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Output",
                $"Validated Adversarial Review report saved to {scenarioOutputPath}.");

            step = "configured build and test run";
            var testRequest = new EngineeringWorkflowTestRunRequest(
                workflowInstanceId,
                preparation.Context.ApprovedWorkspaceRoot,
                Array.AsReadOnly(preparation.Context.ConfiguredTestCommands.ToArray()),
                Array.AsReadOnly(proposal.ProposedFileChanges.ToArray()));
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Tests",
                "Running the configured local build and test commands. The Developer Agent proposal remains a proposal and is not applied to source files.");
            var testRun = RequireResult(
                await _testRunner.RunConfiguredChecksAsync(testRequest, cancellationToken),
                "The configured test runner returned no result.");
            ValidateTestRun(testRun, testRequest.ConfiguredCommands);
            var testOutputPath = _sessionArtifacts.SaveAgentOutput(
                workflowInstanceId, workflow.WorkItemId, "configured-tests", testRun);
            SetArtifactPath(workflowInstanceId, "Build and test output", testOutputPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Output",
                $"Configured build and test evidence saved to {testOutputPath}.");
            workflow = _stateMachine.Transition(
                workflowInstanceId,
                EngineeringWorkflowState.BuildAndTestsCompleted,
                WorkflowSystem,
                "Configured build and test commands completed successfully.");

            step = "secure development review";
            var securityInput = CreateSecurityReviewInput(preparation, proposal, testRun);
            var securityHandoffPath = _sessionArtifacts.SaveAgentHandoff(
                workflowInstanceId, workflow.WorkItemId, "Developer", "Security Review", securityInput);
            SetArtifactPath(workflowInstanceId, "Developer → Security Review handoff", securityHandoffPath);
            securityInput = _sessionArtifacts.ReadAgentHandoff<SecureDevelopmentReviewInput>(securityHandoffPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Agent handoff",
                $"Reloaded the persisted Developer → Security Review handoff from {securityHandoffPath}.");
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Security Review",
                "Agent started to assess the proposal, repository context, and configured test evidence.");
            var securityReview = RequireResult(
                await _agents.ReviewSecurityAsync(securityInput, cancellationToken),
                "Secure development review returned no result.");
            securityReview = SecureDevelopmentReviewAgent.ParseAndValidate(
                SerializeForValidation(securityReview),
                securityInput);
            var securityOutputPath = _sessionArtifacts.SaveAgentOutput(
                workflowInstanceId, workflow.WorkItemId, "security-review", securityReview);
            SetArtifactPath(workflowInstanceId, "Security Review output", securityOutputPath);
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Output",
                $"Validated Security Review report saved to {securityOutputPath}.");

            workflow = _stateMachine.Transition(
                workflowInstanceId,
                EngineeringWorkflowState.ReviewCompleted,
                WorkflowAgent,
                "All three independent review reports completed and validated.");
            workflow = _stateMachine.Transition(
                workflowInstanceId,
                EngineeringWorkflowState.AwaitingDeliveryApproval,
                WorkflowAgent,
                "Complete, separate review reports are ready for human delivery approval.");

            var completion = new EngineeringWorkflowCompletionResult(
                workflow,
                proposal,
                testRun,
                new EngineeringWorkflowReviewBundle(codeReview, scenarioReview, securityReview));
            _continuationResults[workflowInstanceId] = completion;
            Log(workflowInstanceId, GetOrCreateActivityLog(workflowInstanceId), "Orchestrator",
                "Developer, Code Review, Adversarial Review, configured checks, and Security Review are complete. Human delivery approval is required.");
            return completion;
        }
        catch (Exception failure)
        {
            MarkFailed(workflowInstanceId, step, failure);
            throw;
        }
        finally
        {
            _preparations.TryRemove(workflowInstanceId, out _);
            _continuationsInProgress.TryRemove(workflowInstanceId, out _);
        }
    }

    private void MarkFailed(Guid workflowInstanceId, string step, Exception failure)
    {
        try
        {
            var workflow = _stateMachine.GetWorkflow(workflowInstanceId);
            if (workflow.CurrentState is EngineeringWorkflowState.ReadyForPullRequest
                or EngineeringWorkflowState.Rejected
                or EngineeringWorkflowState.Failed)
            {
                return;
            }

            _stateMachine.Transition(
                workflowInstanceId,
                EngineeringWorkflowState.Failed,
                WorkflowSystem,
                $"{step} failed ({failure.GetType().Name}): {failure.Message}");
        }
        catch (Exception transitionFailure)
        {
            throw new AggregateException(
                $"Workflow '{workflowInstanceId}' failed during {step}, and could not be marked failed.",
                failure,
                transitionFailure);
        }
    }

    private static EngineeringWorkflowWorkItem RequireResult(
        EngineeringWorkflowWorkItem? result,
        string message)
    {
        return result ?? throw new InvalidOperationException(message);
    }

    private static T RequireResult<T>(T? result, string message)
        where T : class
    {
        return result ?? throw new InvalidOperationException(message);
    }

    private static void ValidateWorkItem(EngineeringWorkflowWorkItem workItem, string requestedWorkItemId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workItem.WorkItemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workItem.Content);
        if (!string.Equals(workItem.WorkItemId, requestedWorkItemId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Work item provider returned an item with a different ID.");
        }

        if (!workItem.SensitiveContentRedacted)
        {
            throw new InvalidOperationException("Work item content must be redacted before agent analysis.");
        }
    }

    private static void ValidateRepositoryContext(EngineeringWorkflowRepositoryContext context)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context.ApprovedWorkspaceRoot);
        if (!Path.IsPathRooted(context.ApprovedWorkspaceRoot))
        {
            throw new InvalidDataException("Approved workspace root must be an absolute path.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(context.ApprovedTaskScope);
        ArgumentException.ThrowIfNullOrWhiteSpace(context.CodingStandards);
        ArgumentException.ThrowIfNullOrWhiteSpace(context.SecurityRequirements);
        ArgumentException.ThrowIfNullOrWhiteSpace(context.ProposedWorkflow);
        if (!context.SensitiveContextRedacted)
        {
            throw new InvalidOperationException("Repository context must be redacted before agent analysis.");
        }

        ValidateTextList(context.ApprovedFilePaths, "ApprovedFilePaths", requireItems: true);
        ValidateTextList(context.ExplicitlyApprovedRestrictedPaths, "ExplicitlyApprovedRestrictedPaths");
        ValidateTextList(context.ApiContracts, "ApiContracts");
        ValidateTextList(context.DependencyMetadata, "DependencyMetadata");
        ValidateTextList(context.ImportantTransactionNames, "ImportantTransactionNames");
        ValidateTextList(context.ConfiguredTestCommands, "ConfiguredTestCommands", requireItems: true);

        if (context.RepositoryFiles is null
            || context.ArchitectureContext is null
            || context.OperationalEvidence is null
            || context.AdditionalSecurityContext is null)
        {
            throw new ArgumentException("Repository context collections cannot be null.");
        }

        foreach (var file in context.RepositoryFiles)
        {
            if (file is null
                || string.IsNullOrWhiteSpace(file.FilePath)
                || string.IsNullOrWhiteSpace(file.Content)
                || file.Symbols is null
                || file.Symbols.Any(string.IsNullOrWhiteSpace))
            {
                throw new ArgumentException("Repository context contains an invalid file.");
            }
        }

        ValidateSourceContext(context.ArchitectureContext, "ArchitectureContext");
        ValidateSourceContext(context.OperationalEvidence, "OperationalEvidence");
        foreach (var additional in context.AdditionalSecurityContext)
        {
            if (additional is null
                || string.IsNullOrWhiteSpace(additional.Reference)
                || string.IsNullOrWhiteSpace(additional.Content))
            {
                throw new ArgumentException("Additional security context contains an invalid item.");
            }
        }
    }

    private static void ValidateSourceContext(
        IReadOnlyCollection<AdversarialSourceContext> contexts,
        string fieldName)
    {
        foreach (var context in contexts)
        {
            if (context is null
                || string.IsNullOrWhiteSpace(context.Reference)
                || string.IsNullOrWhiteSpace(context.Content))
            {
                throw new ArgumentException($"{fieldName} contains an invalid item.");
            }
        }
    }

    private static void ValidateTextList(
        IReadOnlyCollection<string>? values,
        string fieldName,
        bool requireItems = false)
    {
        if (values is null
            || values.Any(string.IsNullOrWhiteSpace)
            || (requireItems && values.Count == 0))
        {
            throw new ArgumentException($"{fieldName} must contain non-empty values.");
        }
    }

    private static DeveloperAgentInput CreateDeveloperInput(WorkflowPreparation preparation)
    {
        var context = preparation.Context;
        return new DeveloperAgentInput
        {
            ApprovedWorkspaceRoot = context.ApprovedWorkspaceRoot,
            ApprovedTaskScope = context.ApprovedTaskScope,
            ApprovedFilePaths = context.ApprovedFilePaths.ToList(),
            ExplicitlyApprovedRestrictedPaths = context.ExplicitlyApprovedRestrictedPaths.ToList(),
            SensitiveContextRedacted = context.SensitiveContextRedacted,
            ApprovedRequirement = preparation.Requirement,
            ApprovedImpactAnalysis = preparation.Impact,
            RepositorySourceContext = context.RepositoryFiles.ToList(),
            CodingStandards = context.CodingStandards,
            SecurityRequirements = context.SecurityRequirements
        };
    }

    private static ConventionalCodeReviewInput CreateCodeReviewInput(
        WorkflowPreparation preparation,
        DeveloperAgentProposal proposal)
    {
        var sourceFiles = preparation.Context.RepositoryFiles.ToDictionary(
            file => file.FilePath,
            StringComparer.Ordinal);
        var changedPaths = new HashSet<string>(
            proposal.ProposedFileChanges.Select(change => change.FilePath),
            StringComparer.Ordinal);
        var changedFiles = proposal.ProposedFileChanges
            .Select(change => new ConventionalCodeReviewFileContext
            {
                FilePath = change.FilePath,
                Diff = change.PatchBody,
                Content = sourceFiles.TryGetValue(change.FilePath, out var source)
                    ? source.Content
                    : null
            })
            .ToList();
        var relatedFiles = preparation.Context.RepositoryFiles
            .Where(file => !changedPaths.Contains(file.FilePath))
            .Select(file => new ConventionalCodeReviewFileContext
            {
                FilePath = file.FilePath,
                Content = file.Content
            })
            .ToList();

        return new ConventionalCodeReviewInput
        {
            ChangeDescription = $"{preparation.WorkItem.WorkItemId}: {preparation.Requirement.Summary}",
            AcceptanceCriteria = preparation.Requirement.AcceptanceCriteria
                .Select(criterion => criterion.Id is null
                    ? criterion.Description
                    : $"{criterion.Id}: {criterion.Description}")
                .ToList(),
            ChangedFiles = changedFiles,
            RelatedFiles = relatedFiles
        };
    }

    private static AdversarialScenarioReviewInput CreateScenarioReviewInput(
        WorkflowPreparation preparation,
        DeveloperAgentProposal proposal)
    {
        return new AdversarialScenarioReviewInput
        {
            ChangeDescription = $"{preparation.WorkItem.WorkItemId}: {preparation.Requirement.Summary}",
            ProposedDesign = SerializeForValidation(proposal),
            ImportantTransactionNames = preparation.Context.ImportantTransactionNames.ToList(),
            RepositoryFiles = preparation.Context.RepositoryFiles.ToList(),
            ArchitectureContext = preparation.Context.ArchitectureContext.ToList(),
            OperationalEvidence = preparation.Context.OperationalEvidence.ToList()
        };
    }

    private static SecureDevelopmentReviewInput CreateSecurityReviewInput(
        WorkflowPreparation preparation,
        DeveloperAgentProposal proposal,
        EngineeringWorkflowTestRunResult testRun)
    {
        var additionalContext = preparation.Context.AdditionalSecurityContext.ToList();
        additionalContext.Add(new SecureReviewAdditionalContext
        {
            Reference = $"workflow:{preparation.WorkItem.WorkItemId}:developer-proposal",
            Content = SerializeForValidation(proposal)
        });
        additionalContext.Add(new SecureReviewAdditionalContext
        {
            Reference = $"workflow:{preparation.WorkItem.WorkItemId}:test-run",
            Content = JsonSerializer.Serialize(testRun, ValidationJsonOptions)
        });

        var workflowDescription = string.Join(
            Environment.NewLine,
            preparation.Context.ProposedWorkflow,
            $"Configured checks: {string.Join(", ", preparation.Context.ConfiguredTestCommands)}",
            $"Test-run result: {testRun.Summary}");

        return new SecureDevelopmentReviewInput
        {
            ChangeDescription = $"{preparation.WorkItem.WorkItemId}: {preparation.Requirement.Summary}",
            ProposedWorkflow = workflowDescription,
            SecurityRequirements = preparation.Context.SecurityRequirements,
            SensitiveContextRedacted = preparation.Context.SensitiveContextRedacted,
            RepositoryFiles = preparation.Context.RepositoryFiles.ToList(),
            AdditionalContext = additionalContext
        };
    }

    private static void ValidateTestRun(
        EngineeringWorkflowTestRunResult result,
        IReadOnlyList<string> configuredCommands)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result.Summary);
        ValidateTextList(result.ExecutedCommands, "ExecutedCommands", requireItems: true);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Configured build or test commands failed.");
        }

        if (!result.ExecutedCommands.SequenceEqual(configuredCommands, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                "Test runner did not execute exactly the configured command sequence.");
        }
    }

    private static string SerializeForValidation<T>(T value)
    {
        return JsonSerializer.Serialize(value, ValidationJsonOptions);
    }

    private sealed record WorkflowPreparation(
        EngineeringWorkflowWorkItem WorkItem,
        RequirementAnalysisResult Requirement,
        ImpactAnalysisResult Impact,
        EngineeringWorkflowRepositoryContext Context);
}

public sealed record EngineeringWorkflowWorkItem
{
    public required string WorkItemId { get; init; }
    public required string Content { get; init; }
    public required bool SensitiveContentRedacted { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string AssignedTo { get; init; } = string.Empty;
    public string AssignedToOrUnassigned => string.IsNullOrWhiteSpace(AssignedTo) ? "Unassigned" : AssignedTo;
    public string Description { get; init; } = string.Empty;
    public string AcceptanceCriteria { get; init; } = string.Empty;
}

public sealed record EngineeringWorkflowRepositoryContext
{
    public required string ApprovedWorkspaceRoot { get; init; }
    public required string ApprovedTaskScope { get; init; }
    public required List<string> ApprovedFilePaths { get; init; }
    public required List<string> ExplicitlyApprovedRestrictedPaths { get; init; }
    public required bool SensitiveContextRedacted { get; init; }
    public required List<RepositoryFileContext> RepositoryFiles { get; init; }
    public required List<string> ApiContracts { get; init; }
    public required List<string> DependencyMetadata { get; init; }
    public required string CodingStandards { get; init; }
    public required string SecurityRequirements { get; init; }
    public required string ProposedWorkflow { get; init; }
    public required List<string> ImportantTransactionNames { get; init; }
    public required List<AdversarialSourceContext> ArchitectureContext { get; init; }
    public required List<AdversarialSourceContext> OperationalEvidence { get; init; }
    public required List<SecureReviewAdditionalContext> AdditionalSecurityContext { get; init; }
    public required List<string> ConfiguredTestCommands { get; init; }
}

public sealed record EngineeringWorkflowTestRunRequest(
    Guid WorkflowInstanceId,
    string ApprovedWorkspaceRoot,
    IReadOnlyList<string> ConfiguredCommands,
    IReadOnlyList<DeveloperFileChange> ProposedChanges);

public sealed record EngineeringWorkflowTestRunResult
{
    public required bool Succeeded { get; init; }
    public required List<string> ExecutedCommands { get; init; }
    public required string Summary { get; init; }
}

public sealed record EngineeringWorkflowPreparationResult(
    EngineeringWorkflowInstance Workflow,
    EngineeringWorkflowWorkItem WorkItem,
    RequirementAnalysisResult Requirement,
    ImpactAnalysisResult? Impact);

public sealed record RequirementExecutionResult(
    EngineeringWorkflowWorkItem WorkItem,
    RequirementAnalysisResult Requirement,
    string OutputPath);

public sealed record ImpactExecutionResult(
    RequirementExecutionResult RequirementExecution,
    ImpactAnalysisResult Impact,
    string HandoffPath,
    string OutputPath,
    string AgentLoopPath,
    EngineeringWorkflowRepositoryContext Context);

public sealed record EngineeringWorkflowReviewBundle(
    ConventionalCodeReviewReport ConventionalCodeReview,
    AdversarialScenarioReviewReport AdversarialScenarioReview,
    SecureDevelopmentReviewReport SecureDevelopmentReview);

public sealed record EngineeringWorkflowCompletionResult(
    EngineeringWorkflowInstance Workflow,
    DeveloperAgentProposal ImplementationProposal,
    EngineeringWorkflowTestRunResult TestRun,
    EngineeringWorkflowReviewBundle Reviews);
