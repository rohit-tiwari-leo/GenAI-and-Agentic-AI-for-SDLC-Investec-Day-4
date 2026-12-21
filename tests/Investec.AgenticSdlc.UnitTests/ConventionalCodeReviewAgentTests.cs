using System.Text.Json;
using System.Text.Json.Nodes;
using Investec.AgenticSdlc.Agents;

namespace Investec.AgenticSdlc.UnitTests;

public class ConventionalCodeReviewAgentTests
{
    private const string Evidence = "if (amount < 0) return BadRequest();";

    private const string ValidReportJson =
        """
        {
          "Summary": "One evidence-backed input handling finding was identified.",
          "Findings": [
            {
              "FindingId": "CR-001",
              "Title": "Negative values are rejected",
              "Severity": "Low",
              "Category": "InputValidationAndBoundaryHandling",
              "Classification": "ConfirmedDefect",
              "FilePath": "src/PaymentsController.cs",
              "SymbolOrLineReference": "UpdateAmount",
              "Evidence": "if (amount < 0) return BadRequest();",
              "FailureScenario": "A negative amount reaches the rejection branch.",
              "BusinessOrTechnicalImpact": "The caller cannot submit this value.",
              "RecommendedRemediation": "Confirm the supported input range before rejecting it.",
              "SuggestedVerification": "Add tests for negative, zero, and positive values."
            }
          ],
          "ReviewLimitations": []
        }
        """;

    [Fact]
    public void ParseAndValidate_AcceptsFindingWithSuppliedChangedFileEvidence()
    {
        var report = ConventionalCodeReviewAgent.ParseAndValidate(ValidReportJson, CreateInput());

        var finding = Assert.Single(report.Findings);
        Assert.Equal(ReviewFindingClassification.ConfirmedDefect, finding.Classification);
        Assert.Equal(Evidence, finding.Evidence);
        Assert.Equal("CR-001", finding.FindingId);
    }

    [Fact]
    public void ParseAndValidate_NormalizesScalarAndStructuredReviewLimitations()
    {
        var scalarResponse = JsonNode.Parse(ValidReportJson)!.AsObject();
        scalarResponse["ReviewLimitations"] = "Only the supplied diff was reviewed.";
        var scalarReport = ConventionalCodeReviewAgent.ParseAndValidate(
            scalarResponse.ToJsonString(), CreateInput());

        Assert.Equal("Only the supplied diff was reviewed.", scalarReport.ReviewLimitations.Single());

        var objectResponse = JsonNode.Parse(ValidReportJson)!.AsObject();
        objectResponse["ReviewLimitations"] = new JsonObject { ["scope"] = "Demo only" };
        var objectReport = ConventionalCodeReviewAgent.ParseAndValidate(
            objectResponse.ToJsonString(), CreateInput());

        Assert.Contains("Demo only", objectReport.ReviewLimitations.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void CreateDemoFallbackReport_IsLabeledAndDoesNotImplyApproval()
    {
        var report = ConventionalCodeReviewAgent.CreateDemoFallbackReport(CreateInput());

        Assert.StartsWith("DEMO FALLBACK", report.Summary, StringComparison.Ordinal);
        Assert.Empty(report.Findings);
        Assert.Contains(report.ReviewLimitations, limitation => limitation.Contains("does not mean", StringComparison.Ordinal));
    }

    [Fact]
    public void ParseAndValidate_RejectsMissingRequiredFindingField()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!.AsObject().Remove(
            nameof(ConventionalCodeReviewFinding.SuggestedVerification));

        Assert.Throws<JsonException>(
            () => ConventionalCodeReviewAgent.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsFindingForUnsuppliedFile()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!["FilePath"] = "src/Unprovided.cs";

        Assert.Throws<InvalidDataException>(
            () => ConventionalCodeReviewAgent.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsEvidenceNotPresentInSuppliedContext()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!["Evidence"] = "if (invented) return BadRequest();";

        Assert.Throws<InvalidDataException>(
            () => ConventionalCodeReviewAgent.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RequiresConfirmedFindingEvidenceInChangedDiff()
    {
        var input = CreateInput() with
        {
            ChangedFiles =
            [
                new ConventionalCodeReviewFileContext
                {
                    FilePath = "src/PaymentsController.cs",
                    Diff = "@@ -1 +1 @@\n+if (amount == 0) return BadRequest();",
                    Content = "public void UpdateAmount() { " + Evidence + " }"
                }
            ]
        };

        Assert.Throws<InvalidDataException>(
            () => ConventionalCodeReviewAgent.ParseAndValidate(ValidReportJson, input));
    }

    [Fact]
    public void ParseAndValidate_AcceptsPotentialRiskGroundedInRelatedContext()
    {
        var input = CreateInput() with
        {
            ChangedFiles =
            [
                new ConventionalCodeReviewFileContext
                {
                    FilePath = "src/PaymentsController.cs",
                    Diff = "@@ -1 +1 @@\n+ProcessAmount(amount);"
                }
            ],
            RelatedFiles =
            [
                new ConventionalCodeReviewFileContext
                {
                    FilePath = "src/AmountProcessor.cs",
                    Content = "public void UpdateAmount() { " + Evidence + " }"
                }
            ]
        };
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!["Classification"] = "PotentialRisk";
        response["Findings"]![0]!["FilePath"] = "src/AmountProcessor.cs";
        response["Findings"]![0]!["SymbolOrLineReference"] = "UpdateAmount";

        var report = ConventionalCodeReviewAgent.ParseAndValidate(response.ToJsonString(), input);

        Assert.Equal(ReviewFindingClassification.PotentialRisk, Assert.Single(report.Findings).Classification);
    }

    [Fact]
    public void ParseAndValidate_RejectsInvalidSeverity()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!["Severity"] = 1;

        Assert.Throws<JsonException>(
            () => ConventionalCodeReviewAgent.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    private static ConventionalCodeReviewInput CreateInput()
    {
        return new ConventionalCodeReviewInput
        {
            ChangeDescription = "Update amount request handling.",
            AcceptanceCriteria = ["Requests within the supported range are processed."],
            ChangedFiles =
            [
                new ConventionalCodeReviewFileContext
                {
                    FilePath = "src/PaymentsController.cs",
                    Diff = "@@ -1 +1 @@\n+public void UpdateAmount() { " + Evidence + " }",
                    Content = "public void UpdateAmount() { " + Evidence + " }"
                }
            ],
            RelatedFiles = []
        };
    }
}
