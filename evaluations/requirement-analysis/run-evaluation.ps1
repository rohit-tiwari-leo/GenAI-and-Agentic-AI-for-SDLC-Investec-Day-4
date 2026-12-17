param(
    [string]$ApiUrl = "http://localhost:5080"
)

$ErrorActionPreference = "Stop"
$env:REQUIREMENT_ANALYSIS_API_URL = $ApiUrl

try {
    Invoke-WebRequest -Uri "$ApiUrl/openapi/v1.json" -Method Get -TimeoutSec 5 | Out-Null
} catch {
    Write-Error "Start the API first in another terminal: dotnet run --project src/Investec.AgenticSdlc.Api --urls $ApiUrl"
}

npm run lint:eval
npm run eval
