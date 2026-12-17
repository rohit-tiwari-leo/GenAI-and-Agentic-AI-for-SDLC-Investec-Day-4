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

            var path = await store.SaveAsync(item, result, CancellationToken.None);

            Assert.True(File.Exists(path));
            Assert.StartsWith(directory, path, StringComparison.OrdinalIgnoreCase);
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            Assert.Equal("42", document.RootElement.GetProperty("WorkItemId").GetString());
            Assert.Equal("Update a preference", document.RootElement.GetProperty("RequirementAnalysis").GetProperty("Summary").GetString());
            Assert.False(File.ReadAllText(path).Contains("Do not persist the full source story.", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
