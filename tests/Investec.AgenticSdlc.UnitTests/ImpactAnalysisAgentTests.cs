using System.Text.Json;
using System.Text.Json.Nodes;
using Investec.AgenticSdlc.Agents;

namespace Investec.AgenticSdlc.UnitTests;

public class ImpactAnalysisAgentTests
{
    private const string FilePath = "src/Customer.cs";
    private const string Symbol = "Customer.PreferredContactChannel";
    private const string Excerpt = "public string PreferredContactChannel { get; set; }";

    private const string ValidResponseJson =
        """
        {
          "ChangeSummary": "Persist the selected contact channel.",
          "ConfirmedImpact": [
            {
              "ImpactType": "Direct",
              "Description": "Customer exposes the preferred contact channel.",
              "Evidence": [
                { "FilePath": "src/Customer.cs", "Symbols": ["Customer.PreferredContactChannel"] }
              ]
            }
          ],
          "PotentialImpact": [],
          "RepositoryEvidence": [
            {
              "FilePath": "src/Customer.cs",
              "Symbols": ["Customer.PreferredContactChannel"],
              "Excerpt": "public string PreferredContactChannel { get; set; }"
            }
          ],
          "APIAndContractImpact": [],
          "SecurityImpact": [],
          "ConcurrencyAndReliabilityImpact": [],
          "TestImpact": [
            {
              "AcceptanceCriterionId": "AC-01",
              "AcceptanceCriterion": "The preference is saved.",
              "Tests": ["Verify the selected channel is persisted."]
            }
          ],
          "Dependencies": [
            {
              "ImpactType": "Potential",
              "Description": "Cross-repository impact cannot be confirmed because no related-repository evidence was supplied.",
              "Evidence": []
            }
          ],
          "Assumptions": [],
          "Unknowns": [],
          "RecommendedImplementationSequence": ["Confirm persistence behavior."]
        }
        """;

    private static RequirementAnalysisResult Requirement => new()
    {
        WorkItemId = "WI-1042",
        Summary = "Update preferred contact channel",
        BusinessObjective = "Let customers choose how they are contacted.",
        Scope = ["Save the customer's selected channel."],
        OutOfScope = [],
        AcceptanceCriteria =
        [
            new AcceptanceCriterion
            {
                Id = "AC-01",
                Description = "The preference is saved."
            }
        ],
        NonFunctionalRequirements = [],
        SecurityQuestions = [],
        ReliabilityAndConcurrencyQuestions = [],
        Assumptions = [],
        Unknowns = [],
        ClarificationQuestions = []
    };

    private static IReadOnlyCollection<RepositoryFileContext> RepositoryFiles =>
    [
        new RepositoryFileContext
        {
            FilePath = FilePath,
            Symbols = [Symbol],
            Content = Excerpt
        }
    ];

    [Fact]
    public void ParseAndValidate_AcceptsSuppliedEvidenceAndMapsEveryAcceptanceCriterion()
    {
        var result = ImpactAnalysisAgent.ParseAndValidate(ValidResponseJson, Requirement, RepositoryFiles);

        Assert.Equal(FilePath, result.RepositoryEvidence.Single().FilePath);
        Assert.Equal(Symbol, result.RepositoryEvidence.Single().Symbols.Single());
        Assert.Equal("AC-01", result.TestImpact.Single().AcceptanceCriterionId);
    }

    [Fact]
    public void ParseAndValidate_CanonicalizesWhitespaceVariantToExactSuppliedExcerpt()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response["RepositoryEvidence"]![0]!["Excerpt"] = "public   string\nPreferredContactChannel   { get; set; }";

        var result = ImpactAnalysisAgent.ParseAndValidate(response.ToJsonString(), Requirement, RepositoryFiles);

        Assert.Equal(Excerpt, result.RepositoryEvidence.Single().Excerpt);
    }

    [Fact]
    public void ParseAndValidate_DefaultsOmittedOptionalImpactArraysToEmpty()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response.Remove(nameof(ImpactAnalysisResult.ConfirmedImpact));
        response.Remove(nameof(ImpactAnalysisResult.PotentialImpact));
        response.Remove(nameof(ImpactAnalysisResult.RepositoryEvidence));

        var result = ImpactAnalysisAgent.ParseAndValidate(response.ToJsonString(), Requirement, RepositoryFiles);

        Assert.Empty(result.ConfirmedImpact);
        Assert.Empty(result.PotentialImpact);
        Assert.Empty(result.RepositoryEvidence);
    }

    [Fact]
    public void ParseAndValidate_RejectsMissingRequiredSummary()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response.Remove(nameof(ImpactAnalysisResult.ChangeSummary));

        Assert.Throws<JsonException>(
            () => ImpactAnalysisAgent.ParseAndValidate(response.ToJsonString(), Requirement, RepositoryFiles));
    }

    [Fact]
    public void ParseAndValidate_RejectsEvidenceForUnsuppliedFile()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response["RepositoryEvidence"]![0]!["FilePath"] = "src/Unknown.cs";

        Assert.Throws<InvalidDataException>(
            () => ImpactAnalysisAgent.ParseAndValidate(response.ToJsonString(), Requirement, RepositoryFiles));
    }

    [Fact]
    public void ParseAndValidate_RejectsEvidenceForUnsuppliedSymbol()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response["RepositoryEvidence"]![0]!["Symbols"]![0] = "Customer.UnknownProperty";

        Assert.Throws<InvalidDataException>(
            () => ImpactAnalysisAgent.ParseAndValidate(response.ToJsonString(), Requirement, RepositoryFiles));
    }

    [Fact]
    public void ParseAndValidate_RejectsExcerptNotPresentInSuppliedContent()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response["RepositoryEvidence"]![0]!["Excerpt"] = "public string InventedProperty { get; set; }";

        Assert.Throws<InvalidDataException>(
            () => ImpactAnalysisAgent.ParseAndValidate(response.ToJsonString(), Requirement, RepositoryFiles));
    }

    [Fact]
    public void ParseAndValidate_RequiresTestImpactForEveryAcceptanceCriterion()
    {
        var response = JsonNode.Parse(ValidResponseJson)!.AsObject();
        response["TestImpact"] = new JsonArray();

        Assert.Throws<InvalidDataException>(
            () => ImpactAnalysisAgent.ParseAndValidate(response.ToJsonString(), Requirement, RepositoryFiles));
    }
}
