using Azure.AI.Projects;
using Microsoft.Agents.AI;
using System.ClientModel.Primitives;

namespace Investec.AgenticSdlc.Agents;

public static class FoundryAgentFactory
{
    public static AIAgent CreateAgent()
    {
        return CreateAgent("InvestecAgent", "You are a helpful assistant.");
    }

    public static AIAgent CreateAgent(string name, string instructions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(instructions);

        var endpoint = GetRequiredEnvironmentVariable("FOUNDRY_PROJECT_ENDPOINT");
        var modelDeploymentName = GetRequiredEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT_NAME");
        var clientOptions = new AIProjectClientOptions
        {
            NetworkTimeout = TimeSpan.FromMinutes(2),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0)
        };
        var projectClient = new AIProjectClient(
            new Uri(endpoint),
            AzureCredentialFactory.GetFoundryCredential(),
            clientOptions);

        return projectClient.AsAIAgent(
            model: modelDeploymentName,
            name: name,
            instructions: instructions);
    }

    private static string GetRequiredEnvironmentVariable(string name)
    {
        return Environment.GetEnvironmentVariable(name) is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"The {name} environment variable must be set.");
    }
}

