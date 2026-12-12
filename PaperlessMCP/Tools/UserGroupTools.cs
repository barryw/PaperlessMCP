using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using PaperlessMCP.Client;
using PaperlessMCP.Models.Common;

namespace PaperlessMCP.Tools;

[McpServerToolType]
public static class UserGroupTools
{
    [McpServerTool(Name = "paperless_users_list", ReadOnly = true, Destructive = false)]
    [Description("List users visible to the authenticated Paperless account with their IDs, usernames, and display names.")]
    public static async Task<string> ListUsers(
        PaperlessClient client,
        [Description("Page number (default: 1)")] int page = 1,
        [Description("Page size (default: 25, capped by MAX_PAGE_SIZE)")] int pageSize = 25)
    {
        var effectivePageSize = client.GetEffectivePageSize(pageSize);
        var result = await client.GetUsersAsync(page, effectivePageSize).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            var error = result.Error!;
            return JsonSerializer.Serialize(McpErrorResponse.Create(
                ErrorCodes.UpstreamError,
                $"Failed to list users: {error.Message}",
                new { status_code = (int)error.StatusCode, response_body = error.ResponseBody },
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }));
        }

        var users = result.Value!;
        var response = McpResponse<object>.Success(
            users.Results.Select(user => new
            {
                id = user.Id,
                username = user.Username,
                display_name = string.IsNullOrWhiteSpace($"{user.FirstName} {user.LastName}")
                    ? user.Username
                    : $"{user.FirstName} {user.LastName}".Trim()
            }),
            new McpMeta
            {
                Page = page,
                PageSize = effectivePageSize,
                Total = users.Count,
                Next = users.Next,
                PaperlessBaseUrl = client.BaseUrl
            });
        return JsonSerializer.Serialize(response);
    }

    [McpServerTool(Name = "paperless_groups_list", ReadOnly = true, Destructive = false)]
    [Description("List groups visible to the authenticated Paperless account with their IDs and names.")]
    public static async Task<string> ListGroups(
        PaperlessClient client,
        [Description("Page number (default: 1)")] int page = 1,
        [Description("Page size (default: 25, capped by MAX_PAGE_SIZE)")] int pageSize = 25)
    {
        var effectivePageSize = client.GetEffectivePageSize(pageSize);
        var result = await client.GetGroupsAsync(page, effectivePageSize).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            var error = result.Error!;
            return JsonSerializer.Serialize(McpErrorResponse.Create(
                ErrorCodes.UpstreamError,
                $"Failed to list groups: {error.Message}",
                new { status_code = (int)error.StatusCode, response_body = error.ResponseBody },
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }));
        }

        var groups = result.Value!;
        var response = McpResponse<object>.Success(
            groups.Results,
            new McpMeta
            {
                Page = page,
                PageSize = effectivePageSize,
                Total = groups.Count,
                Next = groups.Next,
                PaperlessBaseUrl = client.BaseUrl
            });
        return JsonSerializer.Serialize(response);
    }
}
