# Investec Agentic SDLC — Day 4

This repository starts the Day 4 workflow in small, verifiable phases. **Phase 1** implements the first slice from the Day 3 architecture:

1. A user enters an Azure DevOps work item ID in the Blazor UI and selects **Fetch story**.
2. The .NET API fetches and displays the title, type, state, assignee, description, and acceptance criteria.
3. The user reviews the story and selects **Start Requirement Analysis** to confirm the agent run.
4. The orchestrator passes the redacted work item to only the Requirement Analysis agent in Azure AI Foundry.
5. The UI shows timestamped orchestration and agent activity, elapsed time, validated structured output, and the local output file path.

This phase stops after Requirement Analysis for a human to inspect. The agent does not read or process source files. The structured result is saved under `artifacts/requirement-analysis/` and that output directory is ignored by Git. The workflow does not modify repository source, update DevOps, create a pull request, or deploy anything.

## Run locally

Requirements: .NET 10 SDK, access to the configured Azure DevOps project, and access to the Foundry project and model deployment.

1. Create `src/Investec.AgenticSdlc.Api/appsettings.Development.json` locally (it is ignored by Git) with these settings:

   ```json
   {
     "FOUNDRY_PROJECT_ENDPOINT": "https://prj-investec-agentic-sd-resource.services.ai.azure.com/api/projects/prj-investec-agentic-sdlc-day3",
     "AZURE_AI_MODEL_DEPLOYMENT_NAME": "gpt-6-luna-investec-day3",
     "ADO_ORGANIZATION_URL": "https://dev.azure.com/<organization>",
     "ADO_PROJECT_NAME": "<project-name>"
   }
   ```

2. Restore and build from the repository root:

   ```powershell
   dotnet restore Investec.AgenticSdlc.slnx
   dotnet build Investec.AgenticSdlc.slnx
   ```

3. Start the UI and API:

   ```powershell
   dotnet run --project .\src\Investec.AgenticSdlc.Api\Investec.AgenticSdlc.Api.csproj --launch-profile http
   ```

4. Open [http://127.0.0.1:5081](http://127.0.0.1:5081), enter a work item ID, select **Fetch story**, review the returned details, and then select **Start Requirement Analysis**. Azure DevOps and Foundry use separate sign-ins where required; use the identity authorized for each service.

## Phase 1 checks

Run the test suite from the repository root:

```powershell
dotnet test .\tests\Investec.AgenticSdlc.UnitTests\Investec.AgenticSdlc.UnitTests.csproj
```

The tests verify that orchestration stops after work item retrieval and Requirement Analysis, can use the work item already reviewed in the UI without fetching it twice, validates the structured result, records activity events, and does not fetch repository context or call later agents.

The UI status log is explicit about the current input and operations. During this phase, the agent processes the redacted work item fields only; there is no source file to report as being processed. The output JSON file contains the validated analysis, work item ID, and generation timestamp.

## Project layout

- `src/Investec.AgenticSdlc.Api` — ASP.NET Core API and interactive Blazor UI.
- `src/Investec.AgenticSdlc.Application` — workflow orchestration and state transitions.
- `src/Investec.AgenticSdlc.Infrastructure` — Azure DevOps work item retrieval.
- `src/Investec.AgenticSdlc.Agents` — Foundry-backed Requirement Analysis agent and its output validation.
- `tests/Investec.AgenticSdlc.UnitTests` — offline unit tests for workflow, agent validation, and supporting components.

## Configuration and identity

The Azure DevOps connector requests a token for the Azure DevOps resource and retrieves only the configured work item. Foundry uses the project endpoint and model deployment configured locally. Device sign-in prompts identify which account is needed. Keep credentials and machine-specific configuration out of source control; the development settings file is ignored.

## Next phase

After Phase 1 works in the local environment, the next phase can add Impact Analysis behind the existing first-agent result and tests. Keep each new agent visible as its own UI status and add it to the orchestrator only after its independent path is verified.
