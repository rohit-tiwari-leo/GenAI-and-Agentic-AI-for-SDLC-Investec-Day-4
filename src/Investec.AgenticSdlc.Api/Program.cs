using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Investec.AgenticSdlc.Agents;
using Investec.AgenticSdlc.Application;
using Investec.AgenticSdlc.Infrastructure;
using Investec.AgenticSdlc.Api;

var builder = WebApplication.CreateBuilder(args);
SetEnvironmentFromConfiguration(builder.Configuration, "FOUNDRY_PROJECT_ENDPOINT");
SetEnvironmentFromConfiguration(builder.Configuration, "AZURE_AI_MODEL_DEPLOYMENT_NAME");
builder.Services.AddOpenApi();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddDataProtection().PersistKeysToFileSystem(
    new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, ".data-protection-keys")));
builder.Services.AddSingleton<TokenCredential>(_ => AzureCredentialFactory.GetAzureDevOpsCredential());
builder.Services.AddHttpClient("AzureDevOps");
builder.Services.AddTransient<IWorkItemProvider>(services => new AzureDevOpsWorkItemProvider(
    services.GetRequiredService<IHttpClientFactory>().CreateClient("AzureDevOps"),
    services.GetRequiredService<TokenCredential>(),
    builder.Configuration["ADO_ORGANIZATION_URL"] ?? string.Empty,
    builder.Configuration["ADO_PROJECT_NAME"] ?? string.Empty));
builder.Services.AddTransient<RequirementAnalysisAgent>();
builder.Services.AddSingleton<IEngineeringWorkflowRepository, InMemoryEngineeringWorkflowRepository>();
builder.Services.AddSingleton<EngineeringWorkflowStateMachine>();
builder.Services.AddSingleton<WorkItemFetchConfirmationStore>();
builder.Services.AddSingleton<IRequirementAnalysisOutputStore>(new LocalRequirementAnalysisOutputStore(
    Path.Combine(FindRepositoryRoot(), "artifacts", "requirement-analysis")));
builder.Services.AddSingleton<IEngineeringWorkflowContextProvider>(_ =>
    new LocalRepositoryContextProvider(builder.Configuration["WORKSPACE_ROOT"] ?? FindRepositoryRoot()));
builder.Services.AddSingleton<IEngineeringWorkflowTestRunner, LocalEngineeringWorkflowTestRunner>();
builder.Services.AddSingleton<IEngineeringWorkflowAgentInvoker, FoundryEngineeringWorkflowAgentInvoker>();
builder.Services.AddSingleton<EngineeringWorkflowService>();

var app = builder.Build();
app.MapOpenApi();
app.MapStaticAssets();
app.UseStaticFiles();
app.UseAntiforgery();

app.MapPost("/api/work-items/{workItemId}/fetch", async (
    string workItemId, IWorkItemProvider provider, WorkItemFetchConfirmationStore confirmations,
    CancellationToken cancellationToken) =>
{
    try
    {
        var item = await provider.GetByIdAsync(workItemId, cancellationToken);
        return item is null
            ? Results.NotFound(new { error = $"Azure DevOps work item {workItemId} was not found." })
            : Results.Ok(new { fetchToken = confirmations.Add(item), workItem = item });
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException)
    {
        return Results.Problem(ex.Message, statusCode: ex is HttpRequestException ? 502 : 400,
            title: "Azure DevOps work item fetch failed");
    }
});

// Standalone evaluation endpoint: invokes only the Requirement Analysis agent and never
// fetches an ADO item or advances the engineering workflow.
app.MapPost("/api/evaluations/requirement-analysis", async (
    RequirementAnalysisEvaluationRequest request,
    RequirementAnalysisAgent agent,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.WorkItemId) || string.IsNullOrWhiteSpace(request.WorkItemContent))
        return Results.BadRequest(new { error = "WorkItemId and WorkItemContent are required." });
    if (request.WorkItemId.Length > 100 || request.WorkItemContent.Length > 20_000)
        return Results.BadRequest(new { error = "Evaluation input exceeds the allowed size." });

    try
    {
        var result = await agent.AnalyzeAsync(
            request.WorkItemId,
            SensitiveContentRedactor.Redact(request.WorkItemContent),
            cancellationToken);
        return Results.Ok(result);
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException
                               or System.Text.Json.JsonException or HttpRequestException or Azure.RequestFailedException
                               or System.ClientModel.ClientResultException)
    {
        return Results.Problem(ex.Message, statusCode: 502, title: "Requirement Analysis evaluation failed");
    }
});

app.MapPost("/api/workflows", async (
    StartWorkflowRequest request, EngineeringWorkflowService workflow, CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await workflow.StartAsync(request.WorkItemId, cancellationToken));
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException
                               or HttpRequestException or Azure.RequestFailedException)
    {
        return Results.Problem(ex.Message, statusCode: 502, title: "Workflow preparation failed");
    }
});

app.MapPost("/api/workflows/start", (StartWorkflowRequest request, WorkItemFetchConfirmationStore confirmations,
    EngineeringWorkflowService workflow) =>
{
    if (!confirmations.TryConsume(request.FetchToken, request.WorkItemId, out var reviewedWorkItem)
        || reviewedWorkItem is null)
        return Results.BadRequest(new { error = "Fetch the work item again before starting analysis; the confirmation is missing or expired." });

    var workflowId = Guid.NewGuid();
    _ = Task.Run(async () =>
    {
        try { await workflow.StartAsync(reviewedWorkItem, workflowId, CancellationToken.None); }
        catch { /* The workflow state is marked Failed and is surfaced by the polling endpoint. */ }
    });
    return Results.Accepted($"/api/workflows/{workflowId}", new { workflowId });
});

app.MapGet("/api/workflows/{workflowId:guid}", (Guid workflowId, EngineeringWorkflowService workflow) =>
{
    try
    {
        var instance = workflow.GetWorkflow(workflowId);
        var result = workflow.GetRequirementResult(workflowId);
        return Results.Ok(new
        {
            instance.InstanceId,
            instance.WorkItemId,
            CurrentState = instance.CurrentState,
            TransitionHistory = instance.TransitionHistory,
            WorkItem = result?.WorkItem,
            Requirement = result?.Requirement,
            OutputPath = result?.OutputPath,
            ActivityLog = workflow.GetActivityLog(workflowId)
        });
    }
    catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
});

app.MapPost("/api/workflows/{workflowId:guid}/specification-approval", (
    Guid workflowId, HumanDecisionRequest request, EngineeringWorkflowService workflow) =>
{
    try
    {
        var state = workflow.RecordSpecificationApproval(workflowId, HumanActor(request), request.Reason);
        return Results.Ok(state);
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
    { return Results.BadRequest(new { error = ex.Message }); }
});

app.MapPost("/api/workflows/{workflowId:guid}/continue", async (
    Guid workflowId, EngineeringWorkflowService workflow, CancellationToken cancellationToken) =>
{
    try { return Results.Ok(await workflow.ContinueAfterSpecificationApprovalAsync(workflowId, cancellationToken)); }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException
                               or HttpRequestException or Azure.RequestFailedException)
    { return Results.Problem(ex.Message, statusCode: 502, title: "Workflow continuation failed"); }
});

app.MapPost("/api/workflows/{workflowId:guid}/delivery-approval", (
    Guid workflowId, HumanDecisionRequest request, EngineeringWorkflowService workflow) =>
{
    try
    {
        return Results.Ok(workflow.RecordDeliveryApproval(workflowId, HumanActor(request), request.Reason));
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
    { return Results.BadRequest(new { error = ex.Message }); }
});

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

static EngineeringWorkflowActor HumanActor(HumanDecisionRequest request) => new()
{
    ActorId = string.IsNullOrWhiteSpace(request.ActorId) ? "demo-human" : request.ActorId,
    ActorType = EngineeringWorkflowActorType.Human
};

static void SetEnvironmentFromConfiguration(IConfiguration configuration, string name)
{
    var value = configuration[name];
    if (!string.IsNullOrWhiteSpace(value)) Environment.SetEnvironmentVariable(name, value);
}

static string FindRepositoryRoot()
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Investec.AgenticSdlc.slnx")))
        directory = directory.Parent;
    return directory?.FullName ?? Directory.GetCurrentDirectory();
}

public sealed record StartWorkflowRequest(string WorkItemId, Guid FetchToken = default);
public sealed record RequirementAnalysisEvaluationRequest(string WorkItemId, string WorkItemContent);
public sealed record HumanDecisionRequest(string ActorId, string Reason);
