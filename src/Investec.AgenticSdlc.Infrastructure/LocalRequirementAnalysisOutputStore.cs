using System.Text.Json;
using Investec.AgenticSdlc.Agents;
using Investec.AgenticSdlc.Application;

namespace Investec.AgenticSdlc.Infrastructure;

public sealed class LocalRequirementAnalysisOutputStore(string outputDirectory) : IRequirementAnalysisOutputStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _outputDirectory = Path.GetFullPath(outputDirectory);

    public async Task<string> SaveAsync(
        EngineeringWorkflowWorkItem workItem,
        RequirementAnalysisResult result,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        ArgumentNullException.ThrowIfNull(result);
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_outputDirectory);

        var safeWorkItemId = string.Concat(workItem.WorkItemId.Select(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '_'));
        var fileName = $"work-item-{safeWorkItemId}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.json";
        var finalPath = Path.Combine(_outputDirectory, fileName);
        var temporaryPath = finalPath + ".tmp";
        var payload = new RequirementAnalysisOutput(DateTimeOffset.UtcNow, workItem.WorkItemId, result);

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

    private sealed record RequirementAnalysisOutput(
        DateTimeOffset GeneratedAtUtc,
        string WorkItemId,
        RequirementAnalysisResult RequirementAnalysis);
}
