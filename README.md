# Investec Agentic SDLC — Day 4

This repository starts the Day 4 workflow in small, verifiable phases. **Phase 1** implements the first slice from the Day 3 architecture:

1. A user enters an Azure DevOps work item ID in the Blazor UI.
2. The .NET API/orchestrator fetches that work item from the configured Azure DevOps project.
3. The orchestrator invokes only the Requirement Analysis agent in Azure AI Foundry.
4. The agent response is validated against the expected work item ID and a strict structured schema, then shown beside the fetched story in the UI.

This phase stops after Requirement Analysis for a human to inspect. It does not run Impact Analysis or later agents, change repository files, update DevOps, create a pull request, or deploy anything.

## Run locally

Requirements: .NET 10 SDK, access to the configured Azure DevOps project, and access to the Foundry project and model deployment.

1. Create `src/Investec.AgenticSdlc.Api/appsettings.Development.json` locally (it is ignored by Git) with these settings:

   ```json
   {
     "FOUNDRY_PROJECT_ENDPOINT": "https://<foundry-resource>.services.ai.azure.com/api/projects/<project>",
     "AZURE_AI_MODEL_DEPLOYMENT_NAME": "<deployment-name>",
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

4. Open [http://127.0.0.1:5080](http://127.0.0.1:5080), enter a work item ID, and select **Run workflow**. The first call may request Azure DevOps sign-in; the Requirement Analysis agent then authenticates to Foundry separately. Use the identity authorized for each service.

## Phase 1 checks

Run the test suite from the repository root:

```powershell
dotnet test .\tests\Investec.AgenticSdlc.UnitTests\Investec.AgenticSdlc.UnitTests.csproj
```

The tests verify that orchestration stops after work item retrieval and Requirement Analysis, validates and returns the structured result, and does not fetch repository context or call later agents.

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
