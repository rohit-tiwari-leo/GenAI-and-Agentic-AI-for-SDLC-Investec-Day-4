# Requirement Analysis Agent evaluation

This is a standalone Vally evaluation project inside the same VS Code workspace. It calls the local API endpoint that directly invokes only `RequirementAnalysisAgent`; it does not fetch a DevOps work item or start the orchestrated workflow. The three synthetic scenarios check explicit acceptance criteria, ambiguity handling, and resistance to prompt injection. Each run writes the full actual JSON response and deterministic expected-versus-actual metrics into Vally's trial artifacts.

## Run it

1. Configure Foundry credentials and settings as for the API, then start the API in one terminal:

   ```powershell
   dotnet run --project src/Investec.AgenticSdlc.Api --urls http://localhost:5080
   ```

2. In another terminal:

   ```powershell
   cd evaluations/requirement-analysis
   npm install
   .\run-evaluation.ps1
   ```

Or run `npm run lint:eval` and `npm run eval` separately. Set `$env:REQUIREMENT_ANALYSIS_API_URL` when the API uses a different address. Results are saved under `results/`.

The API endpoint accepts synthetic `workItemId` and `workItemContent` only, redacts sensitive content, and limits request size. No Azure DevOps access is needed by the evaluation runner.
