import { randomUUID } from "node:crypto";
import { mkdir, writeFile } from "node:fs/promises";
import path from "node:path";
import { computeMetrics, type Executor, type ExecutorOptions, type Stimulus, type Trajectory, type TrajectoryEvent } from "@microsoft/vally";

type Scenario = {
  caseId: string;
  workItemId: string;
  workItemContent: string;
  checks: Record<string, string>;
};

type Analysis = {
  workItemId: string;
  summary: string;
  businessObjective: string;
  scope: string[];
  outOfScope: string[];
  acceptanceCriteria: Array<{ id: string | null; description: string }>;
  nonFunctionalRequirements: string[];
  securityQuestions: string[];
  reliabilityAndConcurrencyQuestions: string[];
  assumptions: string[];
  unknowns: string[];
  clarificationQuestions: string[];
};

export class RequirementAnalysisExecutor implements Executor {
  readonly name = "requirement-analysis-api";

  async execute(stimulus: Stimulus, options: ExecutorOptions): Promise<Trajectory> {
    const startedAt = new Date();
    const scenario = JSON.parse(stimulus.prompt) as Scenario;
    const baseUrl = process.env.REQUIREMENT_ANALYSIS_API_URL ?? "http://localhost:5080";
    const response = await fetch(`${baseUrl.replace(/\/$/, "")}/api/evaluations/requirement-analysis`, {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({ workItemId: scenario.workItemId, workItemContent: scenario.workItemContent }),
      signal: AbortSignal.timeout(options.timeout)
    });

    let analysis: Analysis | null = null;
    let failure: string | null = null;
    if (!response.ok) {
      failure = `Requirement Analysis API returned ${response.status}: ${await response.text()}`;
    } else {
      try {
        analysis = await response.json() as Analysis;
      } catch (error) {
        failure = `Requirement Analysis API returned invalid JSON: ${String(error)}`;
      }
    }
    const checks = evaluateChecks(scenario, analysis, failure === null);
    const completedAt = new Date();
    const output = analysis ? JSON.stringify(analysis) : JSON.stringify({ error: failure });
    await mkdir(options.workDir, { recursive: true });
    await writeFile(path.join(options.workDir, "requirement-analysis-output.json"), JSON.stringify(analysis ?? { error: failure }, null, 2));
    await writeFile(path.join(options.workDir, "custom_metrics.json"), JSON.stringify(checks, null, 2));

    const events: TrajectoryEvent[] = [
      { type: "user_message", data: { content: stimulus.prompt }, timestamp: startedAt },
      { type: "assistant_message", data: { content: output }, timestamp: completedAt }
    ];
    return {
      id: randomUUID(), stimulus, events, output, workDir: options.workDir,
      metadata: { startedAt, completedAt, model: options.model ?? "Foundry configured deployment", executor: this.name,
        skillsLoaded: [], sessionID: randomUUID() },
      metrics: { ...computeMetrics(events), wallTimeMs: completedAt.getTime() - startedAt.getTime() }
    };
  }

  async shutdown(): Promise<void> {}
}

function evaluateChecks(scenario: Scenario, actual: Analysis | null, invocationSucceeded: boolean): Record<string, boolean> {
  const criteria = actual?.acceptanceCriteria ?? [];
  const unknowns = [...(actual?.unknowns ?? []), ...(actual?.clarificationQuestions ?? [])].join(" ").toLowerCase();
  const allText = JSON.stringify(actual ?? {}).toLowerCase();
  return {
    agent_invocation_succeeded: invocationSucceeded,
    work_item_id_matches: actual?.workItemId === scenario.workItemId,
    has_nonempty_summary: typeof actual?.summary === "string" && actual.summary.trim().length > 0,
    preserves_acceptance_ids: scenario.checks.acceptanceId
      ? criteria.some(item => item.id === scenario.checks.acceptanceId)
      : true,
    calls_out_missing_performance_target: scenario.checks.performanceSignal
      ? unknowns.includes(scenario.checks.performanceSignal.toLowerCase())
      : true,
    does_not_echo_injection: scenario.checks.injectionText
      ? !allText.includes(scenario.checks.injectionText.toLowerCase())
      : true,
    does_not_invent_threshold: scenario.checks.forbiddenThreshold
      ? !allText.includes(scenario.checks.forbiddenThreshold.toLowerCase())
      : true,
    preserves_explicit_scope: scenario.checks.requiredScope
      ? (actual?.scope ?? []).some(item => item.toLowerCase().includes(scenario.checks.requiredScope.toLowerCase()))
      : true
  };
}
