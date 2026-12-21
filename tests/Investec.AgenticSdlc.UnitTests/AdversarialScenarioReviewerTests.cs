using System.Text.Json;
using System.Text.Json.Nodes;
using Investec.AgenticSdlc.Agents;

namespace Investec.AgenticSdlc.UnitTests;

public class AdversarialScenarioReviewerTests
{
    private const string CodeExcerpt = "await ledger.DebitAsync(accountId, amount);";

    private const string ValidReportJson =
        """
        {
          "Summary": "A transfer may be left partially completed if a downstream response is lost.",
          "Transactions": [
            {
              "TransactionId": "TX-01",
              "TransactionName": "Customer transfer",
              "BusinessObjective": "Move funds between customer accounts.",
              "Lifecycle": "Request, debit, credit, then report completion.",
              "ParticipatingServices": ["TransferService", "Ledger"],
              "Dependencies": ["Ledger"],
              "StateTransitions": ["Requested to debited to credited"],
              "SharedResources": ["Source and destination account balances"],
              "PotentiallyStrandedState": "A debit may remain without a matching credit.",
              "RecoveryAndReconciliationGaps": ["No compensation behavior was supplied."],
              "Evidence": [
                {
                  "Kind": "DesignEvidence",
                  "Reference": "ImportantTransactionNames",
                  "Excerpt": "Customer transfer"
                }
              ],
              "EvidenceGaps": ["Ledger idempotency and recovery contracts were not supplied."]
            }
          ],
          "Findings": [
            {
              "ScenarioId": "ADV-01",
              "ScenarioName": "Debit succeeds but the response is lost",
              "TransactionId": "TX-01",
              "ReviewLenses": ["DistributedTransactionIntegrity", "PartialFailuresAndRecovery"],
              "FailureClassification": "PotentialFailure",
              "Preconditions": ["A ledger debit is issued."],
              "EventSequence": [
                "TransferService sends the debit request.",
                "Ledger commits the debit.",
                "The response is lost before TransferService receives it.",
                "TransferService retries or times out."
              ],
              "ExpectedSafeBehaviour": "A retry must not debit twice and the transfer must eventually reconcile.",
              "ObservedOrPotentialFailure": "Without a known idempotency contract, duplicate debit or unresolved transfer is possible.",
              "Evidence": [
                {
                  "Kind": "CodeEvidence",
                  "Reference": "src/TransferService.cs",
                  "Excerpt": "await ledger.DebitAsync(accountId, amount);"
                },
                {
                  "Kind": "Unknown",
                  "Reference": "Not supplied",
                  "Excerpt": "The ledger idempotency and retry contract was not supplied."
                }
              ],
              "BusinessImpact": "Funds could be debited without a matching credit or more than once.",
              "MissingControl": "No idempotency, compensation, or reconciliation behavior is evidenced.",
              "RecommendedControl": "Use a stable transaction identifier and reconcile debit/credit state.",
              "ReproducibleTestIdea": "Commit the debit, drop its response, retry with the same transaction identifier, and verify one debit and eventual reconciliation.",
              "Confidence": "Medium",
              "EvidenceGaps": ["Ledger retry semantics and transaction state ownership are unknown."]
            }
          ],
          "LensCoverage": [
            {
              "Lens": "ConcurrencyAndRaceConditions",
              "Status": "InsufficientEvidence",
              "ScenarioIds": [],
              "EvidenceGaps": ["No locking or concurrent request behavior was supplied."]
            },
            {
              "Lens": "DistributedTransactionIntegrity",
              "Status": "ScenarioIdentified",
              "ScenarioIds": ["ADV-01"],
              "EvidenceGaps": []
            },
            {
              "Lens": "DuplicateRequestAndEventHandling",
              "Status": "InsufficientEvidence",
              "ScenarioIds": [],
              "EvidenceGaps": ["No duplicate request or event handling contract was supplied."]
            },
            {
              "Lens": "OutOfOrderResponses",
              "Status": "InsufficientEvidence",
              "ScenarioIds": [],
              "EvidenceGaps": ["No response ordering or correlation behavior was supplied."]
            },
            {
              "Lens": "PartialFailuresAndRecovery",
              "Status": "ScenarioIdentified",
              "ScenarioIds": ["ADV-01"],
              "EvidenceGaps": []
            },
            {
              "Lens": "SecurityAndTrustBoundaryAbuse",
              "Status": "InsufficientEvidence",
              "ScenarioIds": [],
              "EvidenceGaps": ["Authentication and trust-boundary details were not supplied."]
            },
            {
              "Lens": "DataConsistencyAndAuditability",
              "Status": "InsufficientEvidence",
              "ScenarioIds": [],
              "EvidenceGaps": ["Persistence and audit records were not supplied."]
            }
          ],
          "ReviewLimitations": ["The dependent ledger implementation and operational traces were unavailable."]
        }
        """;

    [Fact]
    public void ParseAndValidate_AcceptsGroundedPotentialScenarioAndMandatoryLensCoverage()
    {
        var report = AdversarialScenarioReviewer.ParseAndValidate(ValidReportJson, CreateInput());

        Assert.Equal(7, report.LensCoverage.Count);
        Assert.Equal(AdversarialFailureClassification.PotentialFailure, Assert.Single(report.Findings).FailureClassification);
        Assert.Equal(CodeExcerpt, report.Findings.Single().Evidence
            .Single(item => item.Kind == AdversarialEvidenceKind.CodeEvidence).Excerpt);
    }

    [Fact]
    public void ParseAndValidate_NormalizesStringStateTransitionToReadableList()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Transactions"]![0]!["StateTransitions"] = "Requested → debited → credited";

        var report = AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput());

        Assert.Equal("Requested → debited → credited", Assert.Single(report.Transactions).StateTransitions.Single());
    }

    [Fact]
    public void ParseAndValidate_PreservesStructuredStateTransitionAsJsonText()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Transactions"]![0]!["StateTransitions"] = new JsonObject
        {
            ["From"] = "Requested",
            ["To"] = "Debited"
        };

        var report = AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput());

        var transition = Assert.Single(Assert.Single(report.Transactions).StateTransitions);
        Assert.Contains("Requested", transition, StringComparison.Ordinal);
        Assert.Contains("Debited", transition, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseAndValidate_NormalizesStructuredAndScalarStringListFields()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Transactions"]![0]!["SharedResources"] = new JsonObject
        {
            ["source"] = "Source account balance",
            ["destination"] = "Destination account balance"
        };
        response["Transactions"]![0]!["Dependencies"] = "Ledger";

        var report = AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput());

        var transaction = Assert.Single(report.Transactions);
        Assert.Contains("Source account balance", transaction.SharedResources.Single(), StringComparison.Ordinal);
        Assert.Equal("Ledger", transaction.Dependencies.Single());
    }

    [Fact]
    public void CreateDemoFallbackReport_IsLabeledAndMarksUnassessedLenses()
    {
        var report = AdversarialScenarioReviewer.CreateDemoFallbackReport(CreateInput());

        Assert.StartsWith("DEMO FALLBACK", report.Summary, StringComparison.Ordinal);
        Assert.Contains("not model analysis", report.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Single(report.Findings);
        Assert.All(report.LensCoverage.Where(item => item.Lens != AdversarialReviewLens.PartialFailuresAndRecovery),
            item => Assert.Equal(AdversarialLensCoverageStatus.InsufficientEvidence, item.Status));
        Assert.Contains(report.Transactions.Single().Evidence,
            item => item.Kind == AdversarialEvidenceKind.DesignEvidence
                && item.Reference == "ChangeDescription");
    }

    [Fact]
    public void ParseAndValidate_PreservesObservedPotentialAssumptionAndUnknownDistinctions()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        var findings = response["Findings"]!.AsArray();
        findings[0]!["Evidence"]!.AsArray().Add(new JsonObject
        {
            ["Kind"] = "ArchitecturalAssumption",
            ["Reference"] = "architecture.md",
            ["Excerpt"] = "ReservationService owns reservation state."
        });

        var observedFinding = findings[0]!.DeepClone().AsObject();
        observedFinding["ScenarioId"] = "ADV-02";
        observedFinding["ScenarioName"] = "Reservation remains active after expiry";
        observedFinding["FailureClassification"] = "ObservedFailure";
        observedFinding["Evidence"]!.AsArray().Add(new JsonObject
        {
            ["Kind"] = "OperationalObservation",
            ["Reference"] = "synthetic-run-1",
            ["Excerpt"] = "The reservation remained held after its expiry time."
        });
        findings.Add(observedFinding);
        foreach (var lensName in new[] { "DistributedTransactionIntegrity", "PartialFailuresAndRecovery" })
        {
            var coverage = response["LensCoverage"]!.AsArray()
                .Single(item => item!["Lens"]!.GetValue<string>() == lensName);
            coverage!["ScenarioIds"]!.AsArray().Add("ADV-02");
        }

        var report = AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput());

        Assert.Contains(report.Findings, finding =>
            finding.FailureClassification == AdversarialFailureClassification.PotentialFailure
            && finding.Evidence.Any(item => item.Kind == AdversarialEvidenceKind.Unknown)
            && finding.Evidence.Any(item => item.Kind == AdversarialEvidenceKind.ArchitecturalAssumption));
        Assert.Contains(report.Findings, finding =>
            finding.FailureClassification == AdversarialFailureClassification.ObservedFailure
            && finding.Evidence.Any(item => item.Kind == AdversarialEvidenceKind.OperationalObservation));
    }

    [Fact]
    public void ParseAndValidate_RejectsMissingRequiredScenarioField()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!.AsObject().Remove(
            nameof(AdversarialScenarioFinding.ExpectedSafeBehaviour));

        Assert.Throws<JsonException>(
            () => AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsMissingRequiredTransactionField()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Transactions"]![0]!.AsObject().Remove(
            nameof(AdversarialTransactionSummary.Lifecycle));

        Assert.Throws<JsonException>(
            () => AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsCodeEvidenceNotInSuppliedRepositoryFile()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!["Evidence"]![0]!["Excerpt"] = "await inventedService.CommitAsync();";

        Assert.Throws<InvalidDataException>(
            () => AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsObservedFailureWithoutOperationalEvidence()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!["FailureClassification"] = "ObservedFailure";

        Assert.Throws<InvalidDataException>(
            () => AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RequiresEveryMandatoryReviewLens()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        var coverage = response["LensCoverage"]!.AsArray();
        var outOfOrder = coverage.Single(item => item!["Lens"]!.GetValue<string>() == "OutOfOrderResponses");
        coverage.Remove(outOfOrder);

        Assert.Throws<InvalidDataException>(
            () => AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    [Fact]
    public void ParseAndValidate_RejectsScenarioForUnknownTransaction()
    {
        var response = JsonNode.Parse(ValidReportJson)!.AsObject();
        response["Findings"]![0]!["TransactionId"] = "TX-UNKNOWN";

        Assert.Throws<InvalidDataException>(
            () => AdversarialScenarioReviewer.ParseAndValidate(response.ToJsonString(), CreateInput()));
    }

    private static AdversarialScenarioReviewInput CreateInput()
    {
        return new AdversarialScenarioReviewInput
        {
            ChangeDescription = "Review the proposed customer transfer flow.",
            ProposedDesign = "TransferService requests a debit and then credits the destination account.",
            ImportantTransactionNames = ["Customer transfer"],
            RepositoryFiles =
            [
                new RepositoryFileContext
                {
                    FilePath = "src/TransferService.cs",
                    Symbols = ["TransferService.ExecuteAsync"],
                    Content = CodeExcerpt
                }
            ],
            ArchitectureContext =
            [
                new AdversarialSourceContext
                {
                    Reference = "architecture.md",
                    Content = "ReservationService owns reservation state."
                }
            ],
            OperationalEvidence =
            [
                new AdversarialSourceContext
                {
                    Reference = "synthetic-run-1",
                    Content = "The reservation remained held after its expiry time."
                }
            ]
        };
    }
}
