using System.Net;
using System.Text.Json;
using FluentAssertions;
using PaperlessMCP.Tests.Fixtures;
using PaperlessMCP.Tools;
using RichardSzalay.MockHttp;
using Xunit;

namespace PaperlessMCP.Tests.Tools;

public class UserGroupToolsTests : IDisposable
{
    private readonly MockHttpClientFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ListUsers_ReturnsNamesAndPagination()
    {
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/users/?page=2&page_size=2")
            .Respond("application/json", """{"count":3,"next":"next-page","results":[{"id":1,"username":"alice","first_name":"Alice","last_name":"Smith"},{"id":2,"username":"bob","first_name":"","last_name":""}]}""");

        var result = await UserGroupTools.ListUsers(_factory.Client, page: 2, pageSize: 2);

        using var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        var users = json.RootElement.GetProperty("result");
        users[0].GetProperty("display_name").GetString().Should().Be("Alice Smith");
        users[1].GetProperty("display_name").GetString().Should().Be("bob");
        json.RootElement.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task ListGroups_ReturnsIdsAndNames()
    {
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/groups/?page=1&page_size=25")
            .Respond("application/json", """{"count":1,"next":null,"results":[{"id":7,"name":"Accounting"}]}""");

        var result = await UserGroupTools.ListGroups(_factory.Client);

        using var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result")[0].GetProperty("id").GetInt32().Should().Be(7);
        json.RootElement.GetProperty("result")[0].GetProperty("name").GetString().Should().Be("Accounting");
    }

    [Theory]
    [InlineData("users")]
    [InlineData("groups")]
    public async Task List_WhenForbidden_ReturnsUpstreamError(string collection)
    {
        _factory.MockHandler
            .When(HttpMethod.Get, $"https://paperless.example.com/api/{collection}/*")
            .Respond(HttpStatusCode.Forbidden, "application/json", """{"detail":"Permission denied"}""");

        var result = collection == "users"
            ? await UserGroupTools.ListUsers(_factory.Client)
            : await UserGroupTools.ListGroups(_factory.Client);

        using var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("details").GetProperty("status_code")
            .GetInt32().Should().Be(403);
    }
}
