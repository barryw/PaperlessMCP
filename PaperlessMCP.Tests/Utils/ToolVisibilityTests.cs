using FluentAssertions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PaperlessMCP.Tools;
using PaperlessMCP.Utils;
using Xunit;

namespace PaperlessMCP.Tests.Utils;

public class ToolVisibilityTests
{
    [Fact]
    public void Allowlist_AdvertisesOnlySelectedTools()
    {
        var result = new ListToolsResult
        {
            Tools =
            [
                McpServerTool.Create(typeof(HealthTools).GetMethod(nameof(HealthTools.Ping))!, (object?)null).ProtocolTool,
                McpServerTool.Create(typeof(HealthTools).GetMethod(nameof(HealthTools.GetCapabilities))!, (object?)null).ProtocolTool
            ]
        };

        ToolVisibility.Apply(result, "paperless_ping");

        result.Tools.Select(tool => tool.Name).Should().Equal("paperless_ping");
    }

    [Fact]
    public void Allowlist_RejectsUnknownNames()
    {
        var result = new ListToolsResult
        {
            Tools = [McpServerTool.Create(typeof(HealthTools).GetMethod(nameof(HealthTools.Ping))!, (object?)null).ProtocolTool]
        };

        Action apply = () => ToolVisibility.Apply(result, "paperless_typo");

        apply.Should().Throw<InvalidOperationException>().WithMessage("*paperless_typo*");
    }
}
