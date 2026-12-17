import type { ExecutorRegistry } from "@microsoft/vally";
import { RequirementAnalysisExecutor } from "./requirement-analysis-executor.js";

export function registerExecutors(registry: ExecutorRegistry): void {
  registry.register(new RequirementAnalysisExecutor());
}
