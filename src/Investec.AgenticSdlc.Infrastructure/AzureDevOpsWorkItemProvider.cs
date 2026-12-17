using System.Globalization;
using System.Net.Http.Headers;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Core;
using Investec.AgenticSdlc.Application;

namespace Investec.AgenticSdlc.Infrastructure;

public sealed class AzureDevOpsWorkItemProvider : IWorkItemProvider
{
    private const string AzureDevOpsScope = "499b84ac-1321-427f-aa17-267ca6975798/.default";
    private const string RequestedFields =
        "System.Title,System.WorkItemType,System.State,System.AssignedTo,System.Description,Microsoft.VSTS.Common.AcceptanceCriteria";
    private readonly HttpClient _httpClient;
    private readonly TokenCredential _credential;
    private readonly Uri _organizationUri;
    private readonly string _projectName;

    public AzureDevOpsWorkItemProvider(
        HttpClient httpClient,
        TokenCredential credential,
        string organizationUrl,
        string projectName)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _credential = credential ?? throw new ArgumentNullException(nameof(credential));

        var organizationPath = Uri.TryCreate(organizationUrl, UriKind.Absolute, out var organizationUri)
            ? organizationUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            : [];
        if (organizationUri is null
            || organizationUri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(organizationUri.UserInfo)
            || !string.IsNullOrEmpty(organizationUri.Query)
            || !string.IsNullOrEmpty(organizationUri.Fragment)
            || organizationPath.Length != 1)
        {
            throw new InvalidOperationException(
                "ADO_ORGANIZATION_URL must be an HTTPS Azure DevOps organization URL containing only the organization path.");
        }

        _organizationUri = new Uri(organizationUri.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
        _projectName = projectName?.Trim()
            ?? throw new InvalidOperationException("ADO_PROJECT_NAME must be configured.");
        if (string.IsNullOrWhiteSpace(_projectName))
        {
            throw new InvalidOperationException("ADO_PROJECT_NAME must be configured.");
        }
    }

    public async Task<EngineeringWorkflowWorkItem?> GetByIdAsync(
        string workItemId,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(workItemId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            throw new ArgumentException("Work item ID must be a positive integer.", nameof(workItemId));
        }

        var accessToken = await _credential.GetTokenAsync(
            new TokenRequestContext([AzureDevOpsScope]),
            cancellationToken);

        var requestUri = new Uri(
            _organizationUri,
            $"{Uri.EscapeDataString(_projectName)}/_apis/wit/workitems/{id}"
            + $"?fields={Uri.EscapeDataString(RequestedFields)}&api-version=7.1");
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(responseStream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        if (!root.TryGetProperty("id", out var returnedId)
            || !returnedId.TryGetInt32(out var parsedReturnedId)
            || parsedReturnedId != id)
        {
            throw new InvalidDataException("Azure DevOps returned a work item with an unexpected ID.");
        }

        if (!root.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Azure DevOps returned a work item without fields.");
        }

        var content = new StringBuilder()
            .AppendLine($"Work item ID: {id}")
            .AppendField("Title", Redact(GetStringField(fields, "System.Title")))
            .AppendField("Type", Redact(GetStringField(fields, "System.WorkItemType")))
            .AppendField("State", Redact(GetStringField(fields, "System.State")))
            .AppendField("Assigned to", Redact(GetAssignedToField(fields)))
            .AppendField("Description", NormalizeRichText(GetStringField(fields, "System.Description")))
            .AppendField("Acceptance criteria", NormalizeRichText(GetStringField(fields, "Microsoft.VSTS.Common.AcceptanceCriteria")))
            .ToString()
            .TrimEnd();

        return new EngineeringWorkflowWorkItem
        {
            WorkItemId = id.ToString(CultureInfo.InvariantCulture),
            Content = content,
            SensitiveContentRedacted = true,
            Title = Redact(GetStringField(fields, "System.Title")) ?? string.Empty,
            Type = Redact(GetStringField(fields, "System.WorkItemType")) ?? string.Empty,
            State = Redact(GetStringField(fields, "System.State")) ?? string.Empty,
            AssignedTo = Redact(GetAssignedToField(fields)) ?? string.Empty,
            Description = NormalizeRichText(GetStringField(fields, "System.Description")) ?? string.Empty,
            AcceptanceCriteria = NormalizeRichText(GetStringField(fields, "Microsoft.VSTS.Common.AcceptanceCriteria")) ?? string.Empty
        };
    }

    private static string? Redact(string? value) => value is null ? null : SensitiveContentRedactor.Redact(value);

    private static string? NormalizeRichText(string? value)
    {
        if (value is null) return null;
        var text = Regex.Replace(value, @"<(br|/div|/p|/li|/h[1-6])\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"[ \t]+", " ");
        text = Regex.Replace(text, @" *\n *", "\n");
        return SensitiveContentRedactor.Redact(text).Trim();
    }

    private static string? GetStringField(JsonElement fields, string fieldName)
    {
        return fields.TryGetProperty(fieldName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string? GetAssignedToField(JsonElement fields)
    {
        if (!fields.TryGetProperty("System.AssignedTo", out var value)) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty("displayName", out var displayName)
            && displayName.ValueKind == JsonValueKind.String
                ? displayName.GetString()
                : null;
    }
}

internal static class StringBuilderExtensions
{
    public static StringBuilder AppendField(this StringBuilder builder, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            builder.AppendLine($"{label}: {value}");
        }

        return builder;
    }
}
