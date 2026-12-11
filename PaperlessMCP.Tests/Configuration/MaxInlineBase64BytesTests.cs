using FluentAssertions;
using PaperlessMCP.Configuration;
using PaperlessMCP.Tests.Fixtures;
using PaperlessMCP.Utils;
using Xunit;

namespace PaperlessMCP.Tests.Configuration;

public class MaxInlineBase64BytesTests
{
    [Fact]
    public void Default_IsTwelveKilobytes()
    {
        PaperlessOptions.DefaultMaxInlineBase64Bytes.Should().Be(12 * 1024);
    }

    [Fact]
    public void Option_DefaultsToTwelveKilobytes_WhenNotSet()
    {
        new PaperlessOptions().MaxInlineBase64Bytes
            .Should().Be(PaperlessOptions.DefaultMaxInlineBase64Bytes);
    }

    [Fact]
    public void Client_ReturnsConfiguredValue_WhenPositive()
    {
        using var factory = new MockHttpClientFactory();
        factory.Options.MaxInlineBase64Bytes = 2 * 1024 * 1024;
        factory.Client.MaxInlineBase64Bytes.Should().Be(2 * 1024 * 1024);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Client_FallsBackToDefault_WhenNotPositive(int configured)
    {
        using var factory = new MockHttpClientFactory();
        factory.Options.MaxInlineBase64Bytes = configured;
        factory.Client.MaxInlineBase64Bytes.Should().Be(PaperlessOptions.DefaultMaxInlineBase64Bytes);
    }

    [Theory]
    [InlineData("1", 1024 * 1024)]
    [InlineData("32", 32 * 1024 * 1024)]
    [InlineData("2047", 2047 * 1024 * 1024)]
    public void MiBAlias_OverridesByteLimit_WhenValid(string alias, int expectedBytes)
    {
        ParsingHelpers.ParsePositiveMiB(alias, fallbackBytes: 4096).Should().Be(expectedBytes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("2048")]
    [InlineData("invalid")]
    public void MiBAlias_PreservesByteLimit_WhenInvalid(string? alias)
    {
        ParsingHelpers.ParsePositiveMiB(alias, fallbackBytes: 4096).Should().Be(4096);
    }
}
