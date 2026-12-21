using System.Text.Json;
using Investec.AgenticSdlc.Agents;
using Investec.AgenticSdlc.Application;
using Investec.AgenticSdlc.Infrastructure;

namespace Investec.AgenticSdlc.UnitTests;

public class LocalRequirementAnalysisOutputStoreTests
{
    [Fact]
    public async Task SaveAsync_WritesStructuredResultAndReturnsReadablePath()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"investec-requirement-output-{Guid.NewGuid():N}");
        var sessionId = Guid.NewGuid();
        try
        {
            var store = new LocalRequirementAnalysisOutputStore(directory);
            var item = new EngineeringWorkflowWorkItem
            {
                WorkItemId = "42",
                Content = "Do not persist the full source story.",
                SensitiveContentRedacted = true
            };
            var result = new RequirementAnalysisResult
            {
                WorkItemId = "42",
                Summary = "Update a preference",
                BusinessObjective = "Allow a customer to choose.",
                Scope = ["Save the selected preference."],
                OutOfScope = [],
                AcceptanceCriteria = [new AcceptanceCriterion { Id = "AC-1", Description = "Selection is saved." }],
                NonFunctionalRequirements = [],
                SecurityQuestions = [],
                ReliabilityAndConcurrencyQuestions = [],
                Assumptions = [],
                Unknowns = [],
                ClarificationQuestions = []
            };

            var path = await store.SaveAsync(sessionId, item, result, CancellationToken.None);

            Assert.True(File.Exists(path));
            Assert.StartsWith(directory, path, StringComparison.OrdinalIgnoreCase);
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            Assert.Equal("42", document.RootElement.GetProperty("WorkItemId").GetString());
            Assert.Equal(sessionId, document.RootElement.GetProperty("SessionId").GetGuid());
            Assert.Equal("Update a preference", document.RootElement.GetProperty("RequirementAnalysis").GetProperty("Summary").GetString());
            Assert.False(File.ReadAllText(path).Contains("Do not persist the full source story.", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SessionArtifacts_PersistHandoffOutputsAndAgentLoopUnderSessionFolder()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"investec-session-artifacts-{Guid.NewGuid():N}");
        var sessionId = Guid.NewGuid();
        try
        {
            var store = new LocalRequirementAnalysisOutputStore(directory);
            var item = new EngineeringWorkflowWorkItem
            {
                WorkItemId = "42", Content = "Redacted story", SensitiveContentRedacted = true
            };
            var requirement = new RequirementAnalysisResult
            {
                WorkItemId = "42", Summary = "Update a preference", BusinessObjective = "Allow selection.",
                Scope = ["Save the selection."], OutOfScope = [],
                AcceptanceCriteria = [new AcceptanceCriterion { Id = "AC-1", Description = "Selection is saved." }],
                NonFunctionalRequirements = [], SecurityQuestions = [], ReliabilityAndConcurrencyQuestions = [],
                Assumptions = [], Unknowns = [], ClarificationQuestions = []
            };
            var requirementPath = await store.SaveAsync(sessionId, item, requirement, CancellationToken.None);
            var handoff = new RequirementToImpactHandoff(1, sessionId, "42", DateTimeOffset.UtcNow,
                "Requirement Analysis", "Impact Analysis", requirementPath, requirement);

            var handoffPath = store.SaveRequirementToImpactHandoff(handoff);
            var loaded = store.ReadRequirementToImpactHandoff(handoffPath);
            var developerHandoffPath = store.SaveAgentHandoff(sessionId, "42", "Impact Analysis", "Developer",
                new List<string> { "Build a sample preference rule." });
            var developerHandoff = store.ReadAgentHandoff<List<string>>(developerHandoffPath);
            var developerOutputPath = store.SaveAgentOutput(sessionId, "42", "Developer",
                new Dictionary<string, string> { ["sampleFile"] = "DemoPreferenceChannel.cs" });
            var impactPath = store.SaveImpactOutput(sessionId, "42", new ImpactAnalysisResult
            {
                ChangeSummary = "Preference persistence change", ConfirmedImpact = [], PotentialImpact = [],
                RepositoryEvidence = [], APIAndContractImpact = [], SecurityImpact = [],
                ConcurrencyAndReliabilityImpact = [], TestImpact = [], Dependencies = [], Assumptions = [],
                Unknowns = [], RecommendedImplementationSequence = []
            });
            var loopPath = store.GetAgentLoopPath(sessionId);
            store.AppendAgentLoopEvent(sessionId, new WorkflowActivityEvent(DateTimeOffset.UtcNow, "handoff", "Saved."));

            Assert.Equal(sessionId, loaded.SessionId);
            Assert.Equal("42", loaded.WorkItemId);
            Assert.Equal("Requirement Analysis", loaded.FromAgent);
            Assert.Equal("Impact Analysis", loaded.ToAgent);
            Assert.Equal(requirement.WorkItemId, loaded.RequirementAnalysis.WorkItemId);
            Assert.Equal(requirement.Summary, loaded.RequirementAnalysis.Summary);
            Assert.Equal(requirement.AcceptanceCriteria[0].Description,
                loaded.RequirementAnalysis.AcceptanceCriteria[0].Description);
            Assert.True(File.Exists(requirementPath));
            Assert.True(File.Exists(handoffPath));
            Assert.True(File.Exists(developerHandoffPath));
            Assert.True(File.Exists(developerOutputPath));
            Assert.True(File.Exists(impactPath));
            Assert.Contains("handoff", await File.ReadAllTextAsync(loopPath));
            Assert.Contains("impact-analysis-to-developer", developerHandoffPath, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Build a sample preference rule.", developerHandoff.Single());
            Assert.Contains(sessionId.ToString("N"), requirementPath, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
