using ModelContextProtocol.Protocol;

namespace PaperlessMCP.Utils;

internal static class ToolVisibility
{
    public static ListToolsResult Apply(ListToolsResult result, string? allowlist)
    {
        if (string.IsNullOrWhiteSpace(allowlist))
            return result;

        var names = allowlist.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);
        var unknown = names.Except(result.Tools.Select(tool => tool.Name)).ToArray();
        if (unknown.Length > 0)
            throw new InvalidOperationException($"Unknown MCP_TOOL_ALLOWLIST names: {string.Join(", ", unknown)}");

        result.Tools = result.Tools.Where(tool => names.Contains(tool.Name)).ToList();
        return result;
    }
}
