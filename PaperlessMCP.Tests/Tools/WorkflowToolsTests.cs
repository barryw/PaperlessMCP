using System.Net;
using System.Text.Json;
using FluentAssertions;
using PaperlessMCP.Tests.Fixtures;
using PaperlessMCP.Tools;
using RichardSzalay.MockHttp;
using Xunit;

namespace PaperlessMCP.Tests.Tools;

public class WorkflowToolsTests : IDisposable
{
    private readonly MockHttpClientFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ListAndGet_ReturnNestedTriggersAndActions()
    {
        const string workflow = """{"id":7,"name":"Inbox","order":1,"enabled":false,"triggers":[{"id":2,"type":3}],"actions":[{"id":4,"type":1,"assign_storage_path":5}]}""";
        _factory.MockHandler.When(HttpMethod.Get, "https://paperless.example.com/api/workflows/?page=1&page_size=25")
            .Respond("application/json", $$"""{"count":1,"results":[{{workflow}}]}""");
        _factory.SetupGet("api/workflows/7/", workflow);

        using var listed = JsonDocument.Parse(await WorkflowTools.List(_factory.Client));
        using var fetched = JsonDocument.Parse(await WorkflowTools.Get(_factory.Client, 7));

        listed.RootElement.GetProperty("result")[0].GetProperty("actions")[0]
            .GetProperty("assign_storage_path").GetInt32().Should().Be(5);
        fetched.RootElement.GetProperty("result").GetProperty("triggers")[0]
            .GetProperty("type").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task Create_SendsNestedObjectsDisabledByDefault()
    {
        _factory.MockHandler.When(HttpMethod.Post, "https://paperless.example.com/api/workflows/")
            .WithJsonContent<JsonElement>(body =>
                body.GetProperty("name").GetString() == "Inbox" &&
                !body.GetProperty("enabled").GetBoolean() &&
                body.GetProperty("triggers")[0].GetProperty("type").GetInt32() == 3 &&
                body.GetProperty("actions")[0].GetProperty("assign_storage_path").GetInt32() == 5)
            .Respond("application/json", """{"id":7,"name":"Inbox","enabled":false,"triggers":[{"type":3}],"actions":[{"type":1,"assign_storage_path":5}]}""");

        var result = await WorkflowTools.Create(_factory.Client, "Inbox",
            JsonSerializer.Deserialize<JsonElement>("""[{"type":3}]"""),
            JsonSerializer.Deserialize<JsonElement>("""[{"type":1,"assign_storage_path":5}]"""));

        using var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Update_SendsOnlySpecifiedFields()
    {
        _factory.MockHandler.When(HttpMethod.Patch, "https://paperless.example.com/api/workflows/7/")
            .WithJsonContent<JsonElement>(body =>
                body.GetProperty("name").GetString() == "Fixed" &&
                !body.TryGetProperty("triggers", out _) &&
                !body.TryGetProperty("actions", out _))
            .Respond("application/json", """{"id":7,"name":"Fixed","triggers":[{"id":2,"type":3}],"actions":[{"id":4,"type":1}]}""");

        using var json = JsonDocument.Parse(await WorkflowTools.Update(_factory.Client, 7, name: "Fixed"));

        json.RootElement.GetProperty("result").GetProperty("actions")[0]
            .GetProperty("id").GetInt32().Should().Be(4);
    }

    [Fact]
    public async Task Delete_RequiresConfirmation()
    {
        _factory.SetupGet("api/workflows/7/", """{"id":7,"name":"Inbox"}""");
        _factory.MockHandler.When(HttpMethod.Delete, "https://paperless.example.com/api/workflows/7/")
            .Respond(HttpStatusCode.NoContent);

        using var preview = JsonDocument.Parse(await WorkflowTools.Delete(_factory.Client, 7));
        using var deleted = JsonDocument.Parse(await WorkflowTools.Delete(_factory.Client, 7, confirm: true));

        preview.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("CONFIRMATION_REQUIRED");
        deleted.RootElement.GetProperty("result").GetProperty("deleted").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Update_RejectsMalformedActionsWithoutPatch()
    {
        var malformed = JsonSerializer.Deserialize<JsonElement>("""[{"assign_storage_path":5}]""");

        using var json = JsonDocument.Parse(await WorkflowTools.Update(_factory.Client, 7, actions: malformed));

        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    [Fact]
    public async Task Update_RejectsActionIdFromAnotherWorkflow()
    {
        _factory.SetupGet("api/workflows/7/", """{"id":7,"triggers":[],"actions":[{"id":4,"type":1}]}""");
        var actions = JsonSerializer.Deserialize<JsonElement>("""[{"id":99,"type":1}]""");

        using var json = JsonDocument.Parse(await WorkflowTools.Update(_factory.Client, 7, actions: actions));

        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    [Fact]
    public async Task Get_WhenForbidden_ReportsUpstreamError()
    {
        _factory.MockHandler.When(HttpMethod.Get, "https://paperless.example.com/api/workflows/7/")
            .Respond(HttpStatusCode.Forbidden, "application/json", """{"detail":"Permission denied"}""");

        using var json = JsonDocument.Parse(await WorkflowTools.Get(_factory.Client, 7));

        json.RootElement.GetProperty("error").GetProperty("details").GetProperty("status_code")
            .GetInt32().Should().Be(403);
    }
}
