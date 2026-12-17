using System.Net;
using System.Text;
using Azure.Core;
using Investec.AgenticSdlc.Infrastructure;

namespace Investec.AgenticSdlc.UnitTests;

public class AzureDevOpsWorkItemProviderTests
{
    [Fact]
    public async Task GetByIdAsync_MapsWorkItemAndUsesEntraToken()
    {
        const string responseJson = """
            {
              "id": 42,
              "fields": {
                "System.Title": "Update contact preference",
                "System.WorkItemType": "User Story",
                "System.State": "Active",
                "System.AssignedTo": { "displayName": "Demo User", "uniqueName": "demo@example.test" },
                "System.Description": "<div>Allow a <strong>customer</strong> to choose a channel.&quot;<br></div>",
                "Microsoft.VSTS.Common.AcceptanceCriteria": "Given a customer, when they choose a channel, then it is saved."
              }
            }
            """;
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        });
        var credential = new StubTokenCredential();
        using var httpClient = new HttpClient(handler);
        var provider = CreateProvider(httpClient, credential);

        var workItem = await provider.GetByIdAsync("42", CancellationToken.None);

        Assert.NotNull(workItem);
        Assert.Equal("42", workItem.WorkItemId);
        Assert.Contains("Title: Update contact preference", workItem.Content);
        Assert.Equal("Demo User", workItem.AssignedTo);
        Assert.Contains("Assigned to: Demo User", workItem.Content);
        Assert.Contains("Description: Allow a customer to choose a channel.\"", workItem.Content);
        Assert.DoesNotContain("<div>", workItem.Content);
        Assert.Contains("Acceptance criteria: Given a customer", workItem.Content);
        Assert.True(workItem.SensitiveContentRedacted);
        Assert.Equal(
            "https://dev.azure.com/example-org/Example%20Project/_apis/wit/workitems/42"
            + "?fields=System.Title%2CSystem.WorkItemType%2CSystem.State%2CSystem.AssignedTo%2CSystem.Description"
            + "%2CMicrosoft.VSTS.Common.AcceptanceCriteria&api-version=7.1",
            handler.RequestUri?.AbsoluteUri);
        Assert.Equal("Bearer", handler.AuthorizationScheme);
        Assert.Equal("fake-token", handler.AuthorizationParameter);
        Assert.Equal(
            ["499b84ac-1321-427f-aa17-267ca6975798/.default"],
            credential.RequestedScopes);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNullWhenWorkItemDoesNotExist()
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound));
        using var httpClient = new HttpClient(handler);
        var provider = CreateProvider(httpClient, new StubTokenCredential());

        var workItem = await provider.GetByIdAsync("42", CancellationToken.None);

        Assert.Null(workItem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task GetByIdAsync_RejectsInvalidWorkItemId(string workItemId)
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        var provider = CreateProvider(httpClient, new StubTokenCredential());

        await Assert.ThrowsAsync<ArgumentException>(
            () => provider.GetByIdAsync(workItemId, CancellationToken.None));

        Assert.Null(handler.RequestUri);
    }

    [Fact]
    public async Task GetByIdAsync_DoesNotHideAzureDevOpsHttpErrors()
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.Forbidden));
        using var httpClient = new HttpClient(handler);
        var provider = CreateProvider(httpClient, new StubTokenCredential());

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => provider.GetByIdAsync("42", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
    }

    private static AzureDevOpsWorkItemProvider CreateProvider(
        HttpClient httpClient,
        TokenCredential credential)
    {
        return new AzureDevOpsWorkItemProvider(
            httpClient,
            credential,
            "https://dev.azure.com/example-org",
            "Example Project");
    }

    private sealed class StubTokenCredential : TokenCredential
    {
        public string[] RequestedScopes { get; private set; } = [];

        public override AccessToken GetToken(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken)
        {
            RequestedScopes = requestContext.Scopes.ToArray();
            return new AccessToken("fake-token", DateTimeOffset.UtcNow.AddMinutes(5));
        }

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken)
        {
            RequestedScopes = requestContext.Scopes.ToArray();
            return ValueTask.FromResult(
                new AccessToken("fake-token", DateTimeOffset.UtcNow.AddMinutes(5)));
        }
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> createResponse) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? AuthorizationScheme { get; private set; }
        public string? AuthorizationParameter { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            return Task.FromResult(createResponse(request));
        }
    }
}
