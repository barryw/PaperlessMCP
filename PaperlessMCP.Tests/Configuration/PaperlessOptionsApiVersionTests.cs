using FluentAssertions;
using PaperlessMCP.Configuration;
using PaperlessMCP.Tests.Fixtures;
using Xunit;

namespace PaperlessMCP.Tests.Configuration;

public class PaperlessOptionsApiVersionTests
{
    [Fact]
    public void ApiVersion_IsSharedByPaperlessNgx2And3()
    {
        PaperlessOptions.ApiVersion.Should().Be("9");
        PaperlessOptions.ApiAcceptHeader.Should().Be("application/json; version=9");
    }

    [Fact]
    public void MockHttpClient_UsesSharedApiAcceptHeader()
    {
        using var factory = new MockHttpClientFactory();
        factory.HttpClient.DefaultRequestHeaders.Accept.ToString()
            .Should().Be(PaperlessOptions.ApiAcceptHeader);
    }
}
