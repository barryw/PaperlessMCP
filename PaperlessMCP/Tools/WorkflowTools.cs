using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using PaperlessMCP.Client;
using PaperlessMCP.Models.Common;

namespace PaperlessMCP.Tools;

[McpServerToolType]
public static class WorkflowTools
{
    [McpServerTool(Name = "paperless_workflows_list", ReadOnly = true, Destructive = false)]
    [Description("List workflows with their triggers and actions.")]
    public static async Task<string> List(
        PaperlessClient client,
        [Description("Page number (default: 1)")] int page = 1,
        [Description("Page size (default: 25, capped by MAX_PAGE_SIZE)")] int pageSize = 25)
    {
        var effectivePageSize = client.GetEffectivePageSize(pageSize);
        var result = await client.GetWorkflowsAsync(page, effectivePageSize).ConfigureAwait(false);
        if (!result.IsSuccess)
            return Error(client, "list workflows", result.Error!);

        var workflows = result.Value!;
        return JsonSerializer.Serialize(McpResponse<object>.Success(workflows.Results,
            new McpMeta
            {
                Page = page,
                PageSize = effectivePageSize,
                Total = workflows.Count,
                Next = workflows.Next,
                PaperlessBaseUrl = client.BaseUrl
            }));
    }

    [McpServerTool(Name = "paperless_workflows_get", ReadOnly = true, Destructive = false)]
    [Description("Get a workflow by ID, including its triggers and actions.")]
    public static async Task<string> Get(PaperlessClient client, [Description("Workflow ID")] int id)
    {
        var result = await client.GetWorkflowAsync(id).ConfigureAwait(false);
        return result.IsSuccess
            ? JsonSerializer.Serialize(McpResponse<JsonElement>.Success(result.Value,
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }))
            : Error(client, $"get workflow {id}", result.Error!);
    }

    [McpServerTool(Name = "paperless_workflows_create")]
    [Description("Create a workflow with complete trigger and action arrays. Paperless validates fields within each object.")]
    public static async Task<string> Create(
        PaperlessClient client,
        [Description("Workflow name")] string name,
        [Description("Complete trigger objects, e.g. [{\"type\":3}] for document updates")] JsonElement triggers,
        [Description("Complete action objects, e.g. [{\"type\":1,\"assign_storage_path\":5}]")] JsonElement actions,
        [Description("Sort order (optional)")] int? order = null,
        [Description("Whether workflow runs (default: false for safe creation)")] bool enabled = false)
    {
        if (string.IsNullOrWhiteSpace(name) || order is < 0 || !ValidSteps(triggers) || !ValidSteps(actions) ||
            ContainsExistingIds(triggers) || ContainsExistingIds(actions))
            return ValidationError(client, "name must be non-empty, order non-negative, and triggers/actions arrays of objects with integer types and no existing IDs");

        var request = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["triggers"] = triggers,
            ["actions"] = actions,
            ["enabled"] = enabled
        };
        if (order.HasValue) request["order"] = order.Value;

        var result = await client.CreateWorkflowAsync(request).ConfigureAwait(false);
        return result.IsSuccess
            ? JsonSerializer.Serialize(McpResponse<JsonElement>.Success(result.Value,
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }))
            : Error(client, "create workflow", result.Error!);
    }

    [McpServerTool(Name = "paperless_workflows_update")]
    [Description("Update workflow fields. Omitted fields stay unchanged. If supplied, triggers or actions replace the entire corresponding array; include existing IDs to retain entries.")]
    public static async Task<string> Update(
        PaperlessClient client,
        [Description("Workflow ID")] int id,
        [Description("New name (optional)")] string? name = null,
        [Description("New sort order (optional)")] int? order = null,
        [Description("Enable or disable (optional)")] bool? enabled = null,
        [Description("Complete replacement trigger array (optional; include IDs of entries to retain)")] JsonElement? triggers = null,
        [Description("Complete replacement action array (optional; include IDs of entries to retain)")] JsonElement? actions = null)
    {
        if (name is null && order is null && enabled is null && triggers is null && actions is null)
            return ValidationError(client, "Specify at least one workflow field");
        if (name is not null && string.IsNullOrWhiteSpace(name) || order is < 0 ||
            triggers is { } t && !ValidSteps(t) || actions is { } a && !ValidSteps(a))
            return ValidationError(client, "name must be non-empty, order non-negative, and triggers/actions arrays of objects with integer types");

        if (triggers.HasValue || actions.HasValue)
        {
            var current = await client.GetWorkflowAsync(id).ConfigureAwait(false);
            if (!current.IsSuccess)
                return Error(client, $"get workflow {id}", current.Error!);
            if (triggers is { } suppliedTriggers && !IdsBelongToWorkflow(suppliedTriggers, current.Value, "triggers") ||
                actions is { } suppliedActions && !IdsBelongToWorkflow(suppliedActions, current.Value, "actions"))
                return ValidationError(client, "trigger/action IDs must belong to this workflow and must not repeat");
        }

        var request = new Dictionary<string, object?>();
        if (name is not null) request["name"] = name;
        if (order.HasValue) request["order"] = order.Value;
        if (enabled.HasValue) request["enabled"] = enabled.Value;
        if (triggers.HasValue) request["triggers"] = triggers.Value;
        if (actions.HasValue) request["actions"] = actions.Value;

        var result = await client.UpdateWorkflowAsync(id, request).ConfigureAwait(false);
        return result.IsSuccess
            ? JsonSerializer.Serialize(McpResponse<JsonElement>.Success(result.Value,
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }))
            : Error(client, $"update workflow {id}", result.Error!);
    }

    [McpServerTool(Name = "paperless_workflows_delete", Destructive = true)]
    [Description("Delete a workflow. Requires confirm=true; otherwise returns a dry run.")]
    public static async Task<string> Delete(
        PaperlessClient client,
        [Description("Workflow ID")] int id,
        [Description("Must be true to confirm deletion")] bool confirm = false)
    {
        if (!confirm)
        {
            var workflow = await client.GetWorkflowAsync(id).ConfigureAwait(false);
            if (!workflow.IsSuccess)
                return Error(client, $"get workflow {id}", workflow.Error!);
            var name = workflow.Value.TryGetProperty("name", out var nameValue) ? nameValue.GetString() : null;
            return JsonSerializer.Serialize(McpErrorResponse.Create(
                ErrorCodes.ConfirmationRequired,
                "Deletion requires confirm=true. This is a dry run showing what would be deleted.",
                new { workflow_id = id, name },
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }));
        }

        var result = await client.DeleteWorkflowAsync(id).ConfigureAwait(false);
        return result.IsSuccess
            ? JsonSerializer.Serialize(McpResponse<object>.Success(new { deleted = true, workflow_id = id },
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }))
            : Error(client, $"delete workflow {id}", result.Error!);
    }

    private static bool ValidSteps(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(step =>
            step.ValueKind == JsonValueKind.Object &&
            step.TryGetProperty("type", out var type) &&
            type.ValueKind == JsonValueKind.Number && type.TryGetInt32(out _) &&
            (!step.TryGetProperty("id", out var id) || id.ValueKind == JsonValueKind.Null ||
             id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var number) && number > 0));

    private static bool ContainsExistingIds(JsonElement steps) =>
        steps.EnumerateArray().Any(step =>
            step.TryGetProperty("id", out var id) && id.ValueKind != JsonValueKind.Null);

    private static bool IdsBelongToWorkflow(JsonElement supplied, JsonElement current, string field)
    {
        if (!current.TryGetProperty(field, out var currentSteps) || currentSteps.ValueKind != JsonValueKind.Array)
            return false;
        var existingIds = currentSteps.EnumerateArray()
            .Where(step => step.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number)
            .Select(step => step.GetProperty("id").GetInt32()).ToHashSet();
        var suppliedIds = supplied.EnumerateArray()
            .Where(step => step.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number)
            .Select(step => step.GetProperty("id").GetInt32()).ToArray();
        return suppliedIds.Distinct().Count() == suppliedIds.Length && suppliedIds.All(existingIds.Contains);
    }

    private static string ValidationError(PaperlessClient client, string message) =>
        JsonSerializer.Serialize(McpErrorResponse.Create(ErrorCodes.Validation, message,
            meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }));

    private static string Error(PaperlessClient client, string operation, ApiError error) =>
        JsonSerializer.Serialize(McpErrorResponse.Create(
            error.StatusCode == System.Net.HttpStatusCode.NotFound ? ErrorCodes.NotFound : ErrorCodes.UpstreamError,
            $"Failed to {operation}: {error.Message}",
            new { status_code = (int)error.StatusCode, response_body = error.ResponseBody },
            new McpMeta { PaperlessBaseUrl = client.BaseUrl }));
}
