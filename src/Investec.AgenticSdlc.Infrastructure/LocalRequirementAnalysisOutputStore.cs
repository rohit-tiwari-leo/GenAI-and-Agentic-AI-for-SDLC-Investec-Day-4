using System.Text.Json;
using System.Collections.Concurrent;
using Investec.AgenticSdlc.Agents;
using Investec.AgenticSdlc.Application;

namespace Investec.AgenticSdlc.Infrastructure;

public sealed class LocalRequirementAnalysisOutputStore(string outputDirectory) : IRequirementAnalysisOutputStore, IWorkflowSessionArtifactStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _outputDirectory = Path.GetFullPath(outputDirectory);
    private readonly ConcurrentDictionary<Guid, object> _sessionLocks = new();

    public async Task<string> SaveAsync(
        Guid sessionId,
        EngineeringWorkflowWorkItem workItem,
        RequirementAnalysisResult result,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        ArgumentNullException.ThrowIfNull(result);
        cancellationToken.ThrowIfCancellationRequested();
        var agentDirectory = Path.Combine(GetSessionDirectory(sessionId), "agents", "requirement-analysis");
        Directory.CreateDirectory(agentDirectory);
        var finalPath = Path.Combine(agentDirectory, "output.json");
        var temporaryPath = finalPath + ".tmp";
        var payload = new RequirementAnalysisOutput(DateTimeOffset.UtcNow, sessionId, workItem.WorkItemId, result);

        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, payload, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, finalPath);
            return finalPath;
        }
        catch
        {
            try { File.Delete(temporaryPath); } catch (IOException) { }
            throw;
        }
    }

    public string SaveRequirementToImpactHandoff(RequirementToImpactHandoff handoff)
    {
        ArgumentNullException.ThrowIfNull(handoff);
        var directory = Path.Combine(GetSessionDirectory(handoff.SessionId), "handoffs", "requirement-to-impact");
        Directory.CreateDirectory(directory);
        var finalPath = Path.Combine(directory, "handoff.json");
        WriteJsonAtomically(finalPath, handoff);
        return finalPath;
    }

    public RequirementToImpactHandoff ReadRequirementToImpactHandoff(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var payload = JsonSerializer.Deserialize<RequirementToImpactHandoff>(File.ReadAllText(path))
            ?? throw new InvalidDataException("The Requirement-to-Impact handoff file did not contain a JSON object.");
        return payload;
    }

    public string SaveAgentHandoff<T>(Guid sessionId, string workItemId, string fromAgent, string toAgent, T payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workItemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromAgent);
        ArgumentException.ThrowIfNullOrWhiteSpace(toAgent);
        ArgumentNullException.ThrowIfNull(payload);
        var route = $"{ToArtifactName(fromAgent)}-to-{ToArtifactName(toAgent)}";
        var directory = Path.Combine(GetSessionDirectory(sessionId), "handoffs", route);
        Directory.CreateDirectory(directory);
        var finalPath = Path.Combine(directory, "handoff.json");
        WriteJsonAtomically(finalPath, new AgentHandoff<T>(
            1, sessionId, workItemId, DateTimeOffset.UtcNow, fromAgent, toAgent, payload));
        return finalPath;
    }

    public T ReadAgentHandoff<T>(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var handoff = JsonSerializer.Deserialize<AgentHandoff<T>>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("The agent handoff file did not contain a JSON object.");
        return handoff.Payload ?? throw new InvalidDataException("The agent handoff file did not contain its payload.");
    }

    public string SaveAgentOutput<T>(Guid sessionId, string workItemId, string agentName, T result)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workItemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(agentName);
        ArgumentNullException.ThrowIfNull(result);
        var directory = Path.Combine(GetSessionDirectory(sessionId), "agents", ToArtifactName(agentName));
        Directory.CreateDirectory(directory);
        var finalPath = Path.Combine(directory, "output.json");
        WriteJsonAtomically(finalPath, new AgentOutput<T>(DateTimeOffset.UtcNow, sessionId, workItemId, agentName, result));
        return finalPath;
    }

    public string SaveImpactOutput(Guid sessionId, string workItemId, ImpactAnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var directory = Path.Combine(GetSessionDirectory(sessionId), "agents", "impact-analysis");
        Directory.CreateDirectory(directory);
        var finalPath = Path.Combine(directory, "output.json");
        WriteJsonAtomically(finalPath, new ImpactAnalysisOutput(DateTimeOffset.UtcNow, sessionId, workItemId, result));
        return finalPath;
    }

    public string GetAgentLoopPath(Guid sessionId)
        => Path.Combine(GetSessionDirectory(sessionId), "agent-loop.jsonl");

    public void AppendAgentLoopEvent(Guid sessionId, WorkflowActivityEvent activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var sessionDirectory = GetSessionDirectory(sessionId);
        Directory.CreateDirectory(sessionDirectory);
        var gate = _sessionLocks.GetOrAdd(sessionId, _ => new object());
        lock (gate)
            File.AppendAllText(GetAgentLoopPath(sessionId), JsonSerializer.Serialize(activity) + Environment.NewLine);
    }

    private string GetSessionDirectory(Guid sessionId)
    {
        if (sessionId == Guid.Empty) throw new ArgumentException("Session ID cannot be empty.", nameof(sessionId));
        return Path.Combine(_outputDirectory, sessionId.ToString("N"));
    }

    private static string ToArtifactName(string value)
    {
        var result = new string(value.Trim().ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray());
        while (result.Contains("--", StringComparison.Ordinal)) result = result.Replace("--", "-", StringComparison.Ordinal);
        return result.Trim('-');
    }

    private static void WriteJsonAtomically<T>(string finalPath, T payload)
    {
        var temporaryPath = finalPath + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(payload, JsonOptions));
            File.Move(temporaryPath, finalPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporaryPath); } catch (IOException) { }
            throw;
        }
    }

    private sealed record RequirementAnalysisOutput(
        DateTimeOffset GeneratedAtUtc,
        Guid SessionId,
        string WorkItemId,
        RequirementAnalysisResult RequirementAnalysis);

    private sealed record ImpactAnalysisOutput(
        DateTimeOffset GeneratedAtUtc,
        Guid SessionId,
        string WorkItemId,
        ImpactAnalysisResult ImpactAnalysis);

    private sealed record AgentHandoff<T>(
        int SchemaVersion,
        Guid SessionId,
        string WorkItemId,
        DateTimeOffset CreatedAtUtc,
        string FromAgent,
        string ToAgent,
        T Payload);

    private sealed record AgentOutput<T>(
        DateTimeOffset GeneratedAtUtc,
        Guid SessionId,
        string WorkItemId,
        string AgentName,
        T Result);
}
