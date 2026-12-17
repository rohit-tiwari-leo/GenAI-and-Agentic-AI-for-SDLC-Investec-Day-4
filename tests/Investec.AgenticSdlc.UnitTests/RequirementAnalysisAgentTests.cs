using System.Text.Json;
using System.Text.Json.Nodes;
using Investec.AgenticSdlc.Agents;

namespace Investec.AgenticSdlc.UnitTests;

public class RequirementAnalysisAgentTests
{
    private const string WorkItemId = "WI-1042";

    private const string ValidResponseJson =
        """
        {
          "WorkItemId": "WI-1042",
          "Summary": "Change preferred contact channel",
          "BusinessObjective": "Let customers choose how they are contacted.",
          "Scope": ["Save the customer's selected channel."],
          "OutOfScope": [],
          "AcceptanceCriteria": [
            { "Id": "AC-01", "Description": "The preference is saved." },
            { "Id": null, "Description": "A second criterion has no source identifier." }
          ],
          "NonFunctionalRequirements": [],
          "SecurityQuestions": ["How is the customer authenticated?"],
          "ReliabilityAndConcurrencyQuestions": [],
          "Assumptions": [],
          "Unknowns": ["Supported channels are not specified."],
          "ClarificationQuestions": ["Which channels should be supported?"]
        }
        """;

    [Fact]
    public void ParseAndValidate_PreservesWorkItemAndAcceptanceCriterionIdentifiers()
    {
        var result = RequirementAnalysisAgent.ParseAndValidate(ValidResponseJson, WorkItemId);

        Assert.Equal(WorkItemId, result.WorkItemId);
        Assert.Equal("AC-01", result.AcceptanceCriteria[0].Id);
        Assert.Null(result.AcceptanceCriteria[1].Id);
    }

    [Fact]
    public void ParseAndValidate_RejectsWorkItemIdMismatch()
    {
        var exception = Assert.Throws<InvalidDataException>(
            () => RequirementAnalysisAgent.ParseAndValidate(ValidResponseJson, "WI-2048"));

        Assert.Contains("does not match", exception.Message);
    }

    [Fact]
    public void ParseAndValidate_RejectsMissingRequiredField()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response.Remove(nameof(RequirementAnalysisResult.ClarificationQuestions));

        Assert.Throws<JsonException>(
            () => RequirementAnalysisAgent.ParseAndValidate(response.ToJsonString(), WorkItemId));
    }

    [Fact]
    public void ParseAndValidate_RejectsBlankAcceptanceCriterionIdentifier()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response["AcceptanceCriteria"]![0]!["Id"] = " ";

        Assert.Throws<InvalidDataException>(
            () => RequirementAnalysisAgent.ParseAndValidate(response.ToJsonString(), WorkItemId));
    }

    [Fact]
    public void ParseAndValidate_RejectsNonJsonResponse()
    {
        Assert.Throws<JsonException>(
            () => RequirementAnalysisAgent.ParseAndValidate("not JSON", WorkItemId));
    }
}
