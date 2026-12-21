using System.Text.Json;
using System.Text.Json.Nodes;
using Investec.AgenticSdlc.Agents;

namespace Investec.AgenticSdlc.UnitTests;

public class DeveloperAgentTests
{
    private const string ValidProposalJson =
        """
        {
          "ImplementationTasks": [
            {
              "Description": "Update the preference model and its tests.",
              "FilePaths": ["src/Customer.cs", "tests/CustomerTests.cs"]
            }
          ],
          "FilesExpectedToChange": ["src/Customer.cs", "tests/CustomerTests.cs"],
          "ProposedFileChanges": [
            {
              "FilePath": "src/Customer.cs",
              "ChangeType": "Modify",
              "PatchBody": "@@ -1 +1 @@\n- old\n+ new"
            },
            {
              "FilePath": "tests/CustomerTests.cs",
              "ChangeType": "Modify",
              "PatchBody": "@@ -1 +1 @@\n- old test\n+ new test"
            }
          ],
          "DesignDecisions": ["Keep the existing public API unchanged."],
          "Assumptions": [],
          "TestsToAddOrUpdate": ["Add coverage for the updated preference."],
          "TestsToRun": ["dotnet test"],
          "TestsRun": [],
          "FilesChanged": [],
          "RequiresHumanApproval": true,
          "ChangesApplied": false
        }
        """;

    [Fact]
    public void ParseAndValidate_AcceptsBoundedProposalAndReportsNoAppliedChanges()
    {
        var proposal = DeveloperAgent.ParseAndValidate(ValidProposalJson, CreateInput());

        Assert.True(proposal.RequiresHumanApproval);
        Assert.False(proposal.ChangesApplied);
        Assert.Empty(proposal.FilesChanged);
        Assert.Empty(proposal.TestsRun);
        Assert.Equal(2, proposal.ProposedFileChanges.Count);
    }

    [Fact]
    public void ParseAndValidate_FillsMissingTaskPathOnlyForAnUnambiguousSingleFileScope()
    {
        const string samplePath = "src/Investec.AgenticSdlc.Domain/DemoPreferenceChannel.cs";
        var input = CreateInput() with
        {
            ApprovedTaskScope = $"Update {samplePath} only.",
            ApprovedFilePaths = [samplePath]
        };
        var response = JsonNode.Parse(ValidProposalJson)!.AsObject();
        response["ImplementationTasks"]![0]!["FilePaths"] = new JsonArray();
        response["FilesExpectedToChange"] = new JsonArray(samplePath);
        response["ProposedFileChanges"] = new JsonArray(new JsonObject
        {
            ["FilePath"] = samplePath,
            ["ChangeType"] = "Modify",
            ["PatchBody"] = "@@ -1 +1 @@\n- old\n+ new"
        });

        var proposal = DeveloperAgent.ParseAndValidate(response.ToJsonString(), input);

        Assert.Equal(new[] { samplePath }, proposal.ImplementationTasks.Single().FilePaths);
        Assert.Equal(new[] { samplePath }, proposal.FilesExpectedToChange);
    }

    [Fact]
    public void ParseAndValidate_RejectsMissingRequiredField()
    {
        var response = JsonNode.Parse(ValidProposalJson)!.AsObject();
        response.Remove(nameof(DeveloperAgentProposal.ChangesApplied));

        Assert.Throws<JsonException>(
            () => DeveloperAgent.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsFileOutsideApprovedScope()
    {
        var response = JsonNode.Parse(ValidProposalJson)!.AsObject();
        response["ProposedFileChanges"]![0]!["FilePath"] = "src/Unapproved.cs";

        Assert.Throws<InvalidDataException>(
            () => DeveloperAgent.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsAppliedChangeClaims()
    {
        var response = JsonNode.Parse(ValidProposalJson)!.AsObject();
        response[nameof(DeveloperAgentProposal.ChangesApplied)] = true;

        Assert.Throws<InvalidDataException>(
            () => DeveloperAgent.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsRestrictedPathOutsideApprovedTask()
    {
        var input = CreateInput() with
        {
            ApprovedFilePaths = ["src/Customer.cs", "infra/main.bicep"],
            ExplicitlyApprovedRestrictedPaths = ["infra/main.bicep"]
        };
        var response = JsonNode.Parse(ValidProposalJson)!.AsObject();
        response["FilesExpectedToChange"]!.AsArray().Add("infra/main.bicep");
        response["ProposedFileChanges"]!.AsArray().Add(new JsonObject
        {
            ["FilePath"] = "infra/main.bicep",
            ["ChangeType"] = "Modify",
            ["PatchBody"] = "@@ -1 +1 @@\n- old\n+ new"
        });

        Assert.Throws<InvalidDataException>(
            () => DeveloperAgent.ParseAndValidate(response.ToJsonString(), input));
    }

    [Fact]
    public void CreateProposal_RequiresSecretRedactedContext()
    {
        var input = CreateInput() with { SensitiveContextRedacted = false };

        Assert.Throws<ArgumentException>(() => DeveloperAgent.ParseAndValidate(ValidProposalJson, input));
    }

    private static DeveloperAgentInput CreateInput()
    {
        return new DeveloperAgentInput
        {
            ApprovedWorkspaceRoot = @"C:\approved\workspace",
            ApprovedTaskScope = "Update the customer contact preference model and its tests.",
            ApprovedFilePaths = ["src/Customer.cs", "tests/CustomerTests.cs"],
            ExplicitlyApprovedRestrictedPaths = [],
            SensitiveContextRedacted = true,
            ApprovedRequirement = new RequirementAnalysisResult
            {
                WorkItemId = "WI-1042",
                Summary = "Update preferred contact channel",
                BusinessObjective = "Let customers choose how they are contacted.",
                Scope = ["Save the customer's selected channel."],
                OutOfScope = [],
                AcceptanceCriteria = [],
                NonFunctionalRequirements = [],
                SecurityQuestions = [],
                ReliabilityAndConcurrencyQuestions = [],
                Assumptions = [],
                Unknowns = [],
                ClarificationQuestions = []
            },
            ApprovedImpactAnalysis = new ImpactAnalysisResult
            {
                ChangeSummary = "Update the customer preference model.",
                ConfirmedImpact = [],
                PotentialImpact = [],
                RepositoryEvidence = [],
                APIAndContractImpact = [],
                SecurityImpact = [],
                ConcurrencyAndReliabilityImpact = [],
                TestImpact = [],
                Dependencies = [],
                Assumptions = [],
                Unknowns = [],
                RecommendedImplementationSequence = []
            },
            RepositorySourceContext =
            [
                new RepositoryFileContext
                {
                    FilePath = "src/Customer.cs",
                    Symbols = ["Customer"],
                    Content = "public sealed class Customer { }"
                }
            ],
            CodingStandards = "Use nullable reference types and existing project conventions.",
            SecurityRequirements = "Validate all external inputs."
        };
    }
}
