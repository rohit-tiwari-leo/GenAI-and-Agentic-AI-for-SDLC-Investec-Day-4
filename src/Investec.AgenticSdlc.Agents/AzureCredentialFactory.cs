using Azure.Core;
using Azure.Identity;

namespace Investec.AgenticSdlc.Agents;

public static class AzureCredentialFactory
{
    private const string FoundryTenantId = "d4655917-f93a-4cbd-ba92-9c04e3b78854";
    private static readonly AsyncLocal<Guid?> ActiveOperation = new();
    private static readonly Lazy<TokenCredential> DevOpsCredential = new(() => CreateCredential("Azure DevOps corporate account", null));
    private static readonly Lazy<TokenCredential> FoundryCredential = new(() => CreateCredential("Azure AI Foundry personal Microsoft account", FoundryTenantId));

    public static TokenCredential GetAzureDevOpsCredential() => DevOpsCredential.Value;
    public static TokenCredential GetFoundryCredential() => FoundryCredential.Value;

    public static event Action<Guid?, AzureDeviceCodePrompt>? DeviceCodePrompted;

    public static IDisposable BeginDeviceCodeOperation(Guid operationId)
    {
        var previous = ActiveOperation.Value;
        ActiveOperation.Value = operationId;
        return new OperationScope(() => ActiveOperation.Value = previous);
    }

    private static TokenCredential CreateCredential(string purpose, string? tenantId)
    {
        return new DeviceCodeCredential(new DeviceCodeCredentialOptions
        {
            TenantId = tenantId,
            TokenCachePersistenceOptions = new TokenCachePersistenceOptions
            {
                Name = "Investec.AgenticSdlc"
            },
            DeviceCodeCallback = (info, _) =>
            {
                Console.WriteLine();
                Console.WriteLine($"Azure sign-in is required for {purpose}. Open this page in Edge and enter the displayed code:");
                Console.WriteLine(info.Message);
                DeviceCodePrompted?.Invoke(ActiveOperation.Value, new(
                    info.VerificationUri.ToString(), info.UserCode, purpose, info.ExpiresOn));
                return Task.CompletedTask;
            }
        });
    }

    private sealed class OperationScope(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

public sealed record AzureDeviceCodePrompt(string VerificationUri, string UserCode, string Purpose, DateTimeOffset ExpiresOn);
