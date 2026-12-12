using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using PaperlessMCP.Client;
using PaperlessMCP.Models.Common;
using PaperlessMCP.Models.CustomFields;

namespace PaperlessMCP.Tools;

/// <summary>
/// MCP tools for custom field operations.
/// </summary>
[McpServerToolType]
public static class CustomFieldTools
{
    [McpServerTool(Name = "paperless_custom_fields_list", ReadOnly = true, Destructive = false)]
    [Description("List all custom field definitions with pagination.")]
    public static async Task<string> List(
        PaperlessClient client,
        [Description("Page number (default: 1)")] int page = 1,
        [Description("Page size (default: 25, capped by MAX_PAGE_SIZE)")] int pageSize = 25)
    {
        var effectivePageSize = client.GetEffectivePageSize(pageSize);
        var listResult = await client.GetCustomFieldsWithResultAsync(page, effectivePageSize).ConfigureAwait(false);
        if (!listResult.IsSuccess)
        {
            var error = listResult.Error!;
            return JsonSerializer.Serialize(McpErrorResponse.Create(
                ErrorCodes.UpstreamError,
                $"Failed to list custom fields: {error.Message}",
                new { status_code = (int)error.StatusCode, response_body = error.ResponseBody },
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }));
        }

        var result = listResult.Value!;

        var response = McpResponse<object>.Success(
            result.Results,
            new McpMeta
            {
                Page = page,
                PageSize = effectivePageSize,
                Total = result.Count,
                Next = result.Next,
                PaperlessBaseUrl = client.BaseUrl
            }
        );
        return JsonSerializer.Serialize(response);
    }

    [McpServerTool(Name = "paperless_custom_fields_get", ReadOnly = true, Destructive = false)]
    [Description("Get a custom field definition by its ID.")]
    public static async Task<string> Get(
        PaperlessClient client,
        [Description("Custom field ID")] int id)
    {
        var customField = await client.GetCustomFieldAsync(id).ConfigureAwait(false);

        if (customField == null)
        {
            var errorResponse = McpErrorResponse.Create(
                ErrorCodes.NotFound,
                $"Custom field with ID {id} not found",
                meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(errorResponse);
        }

        var response = McpResponse<CustomField>.Success(
            customField,
            new McpMeta { PaperlessBaseUrl = client.BaseUrl }
        );
        return JsonSerializer.Serialize(response);
    }

    [McpServerTool(Name = "paperless_custom_fields_create")]
    [Description("Create a new custom field definition.")]
    public static async Task<string> Create(
        PaperlessClient client,
        [Description("Custom field name")] string name,
        [Description("Data type: string, url, date, boolean, integer, float, monetary, documentlink, select")] string dataType,
        [Description("Select options (comma-separated, for 'select' type only)")] string? selectOptions = null,
        [Description("Default currency (for 'monetary' type only)")] string? defaultCurrency = null)
    {
        CustomFieldExtraData? extraData = null;

        if (dataType == CustomFieldDataType.Select && !string.IsNullOrEmpty(selectOptions))
        {
            extraData = new CustomFieldExtraData
            {
                SelectOptions = BuildSelectOptions(selectOptions)
            };
        }
        else if (dataType == CustomFieldDataType.Monetary && !string.IsNullOrEmpty(defaultCurrency))
        {
            extraData = new CustomFieldExtraData
            {
                DefaultCurrency = defaultCurrency
            };
        }

        var request = new CustomFieldCreateRequest
        {
            Name = name,
            DataType = dataType,
            ExtraData = extraData
        };

        var customField = await client.CreateCustomFieldAsync(request).ConfigureAwait(false);

        if (customField == null)
        {
            var errorResponse = McpErrorResponse.Create(
                ErrorCodes.UpstreamError,
                "Failed to create custom field",
                meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(errorResponse);
        }

        var response = McpResponse<CustomField>.Success(
            customField,
            new McpMeta { PaperlessBaseUrl = client.BaseUrl }
        );
        return JsonSerializer.Serialize(response);
    }

    [McpServerTool(Name = "paperless_custom_fields_update")]
    [Description("Update an existing custom field definition.")]
    public static async Task<string> Update(
        PaperlessClient client,
        [Description("Custom field ID")] int id,
        [Description("New name (optional)")] string? name = null,
        [Description("Select options (comma-separated, for 'select' type only, optional)")] string? selectOptions = null,
        [Description("Default currency (for 'monetary' type only, optional)")] string? defaultCurrency = null)
    {
        CustomFieldExtraData? extraData = null;

        if (!string.IsNullOrEmpty(selectOptions))
        {
            var existingField = await client.GetCustomFieldAsync(id).ConfigureAwait(false);
            if (existingField == null)
            {
                var errorResponse = McpErrorResponse.Create(
                    ErrorCodes.NotFound,
                    $"Custom field with ID {id} not found or update failed",
                    meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
                );
                return JsonSerializer.Serialize(errorResponse);
            }

            extraData = new CustomFieldExtraData
            {
                SelectOptions = BuildSelectOptions(selectOptions, existingField.ExtraData?.SelectOptions)
            };
        }
        else if (!string.IsNullOrEmpty(defaultCurrency))
        {
            extraData = new CustomFieldExtraData
            {
                DefaultCurrency = defaultCurrency
            };
        }

        var request = new CustomFieldUpdateRequest
        {
            Name = name,
            ExtraData = extraData
        };

        var customField = await client.UpdateCustomFieldAsync(id, request).ConfigureAwait(false);

        if (customField == null)
        {
            var errorResponse = McpErrorResponse.Create(
                ErrorCodes.NotFound,
                $"Custom field with ID {id} not found or update failed",
                meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(errorResponse);
        }

        var response = McpResponse<CustomField>.Success(
            customField,
            new McpMeta { PaperlessBaseUrl = client.BaseUrl }
        );
        return JsonSerializer.Serialize(response);
    }

    [McpServerTool(Name = "paperless_custom_fields_delete")]
    [Description("Delete a custom field definition. Requires explicit confirmation.")]
    public static async Task<string> Delete(
        PaperlessClient client,
        [Description("Custom field ID")] int id,
        [Description("Must be true to confirm deletion")] bool confirm = false)
    {
        if (!confirm)
        {
            var customField = await client.GetCustomFieldAsync(id).ConfigureAwait(false);

            if (customField == null)
            {
                var notFoundResponse = McpErrorResponse.Create(
                    ErrorCodes.NotFound,
                    $"Custom field with ID {id} not found",
                    meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
                );
                return JsonSerializer.Serialize(notFoundResponse);
            }

            var dryRunResponse = McpErrorResponse.Create(
                ErrorCodes.ConfirmationRequired,
                "Deletion requires confirm=true. This is a dry run showing what would be deleted.",
                new { custom_field_id = id, name = customField.Name, data_type = customField.DataType },
                new McpMeta { PaperlessBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(dryRunResponse);
        }

        var success = await client.DeleteCustomFieldAsync(id).ConfigureAwait(false);

        if (!success)
        {
            var errorResponse = McpErrorResponse.Create(
                ErrorCodes.UpstreamError,
                $"Failed to delete custom field with ID {id}",
                meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(errorResponse);
        }

        var response = McpResponse<object>.Success(
            new { deleted = true, custom_field_id = id },
            new McpMeta { PaperlessBaseUrl = client.BaseUrl }
        );
        return JsonSerializer.Serialize(response);
    }

    [McpServerTool(Name = "paperless_custom_fields_assign")]
    [Description("Queue assignment of a custom field value to a document without changing other custom fields.")]
    public static async Task<string> Assign(
        PaperlessClient client,
        [Description("Document ID")] int documentId,
        [Description("Custom field ID")] int fieldId,
        [Description("Value to assign (string, number, boolean, or date depending on field type; comma-separated document IDs for 'documentlink')")] string value)
    {
        // Verify document exists before queuing the edit.
        var document = await client.GetDocumentAsync(documentId).ConfigureAwait(false);

        if (document == null)
        {
            var notFoundResponse = McpErrorResponse.Create(
                ErrorCodes.NotFound,
                $"Document with ID {documentId} not found",
                meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(notFoundResponse);
        }

        // Get field definition to understand the data type
        var field = await client.GetCustomFieldAsync(fieldId).ConfigureAwait(false);

        if (field == null)
        {
            var notFoundResponse = McpErrorResponse.Create(
                ErrorCodes.NotFound,
                $"Custom field with ID {fieldId} not found",
                meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(notFoundResponse);
        }

        // Parse value based on field type
        object? parsedValue = field.DataType switch
        {
            CustomFieldDataType.Boolean => bool.TryParse(value, out var b) ? b : null,
            CustomFieldDataType.Integer => int.TryParse(value, out var i) ? i : null,
            CustomFieldDataType.Float => double.TryParse(value, out var d) ? d : null,
            CustomFieldDataType.Date => value, // Keep as string for dates
            CustomFieldDataType.DocumentLink => ParseDocumentLinkIds(value),
            _ => value
        };

        if (parsedValue == null)
        {
            return JsonSerializer.Serialize(McpErrorResponse.Create(
                ErrorCodes.Validation,
                $"Invalid value for custom field type {field.DataType}",
                meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }));
        }

        // Paperless bulk edit changes only this field; PATCH requires resending every existing field.
        var (success, bulkError) = await client.BulkEditDocumentsAsync([documentId], "modify_custom_fields",
            new
            {
                add_custom_fields = new Dictionary<int, object> { [fieldId] = parsedValue },
                remove_custom_fields = Array.Empty<int>()
            }).ConfigureAwait(false);

        if (!success)
        {
            var errorResponse = McpErrorResponse.Create(
                ErrorCodes.UpstreamError,
                $"Failed to assign custom field to document: {bulkError}",
                meta: new McpMeta { PaperlessBaseUrl = client.BaseUrl }
            );
            return JsonSerializer.Serialize(errorResponse);
        }

        var response = McpResponse<object>.Success(
            new
            {
                document_id = documentId,
                field_id = fieldId,
                field_name = field.Name,
                value = parsedValue,
                queued = true,
                message = "Custom field assignment queued"
            },
            new McpMeta { PaperlessBaseUrl = client.BaseUrl }
        );
        return JsonSerializer.Serialize(response);
    }

    /// <summary>
    /// Paperless-ngx expects a documentlink field's value to be a JSON array of
    /// linked document IDs, not a plain string. Parses a comma-separated list of
    /// IDs into that shape; returns null if any entry fails to parse as an int.
    /// </summary>
    private static List<int>? ParseDocumentLinkIds(string value)
    {
        var parts = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length == 0)
        {
            return null;
        }

        var ids = new List<int>(parts.Length);
        foreach (var part in parts)
        {
            if (!int.TryParse(part, out var id))
            {
                return null;
            }

            ids.Add(id);
        }

        return ids;
    }

    private static List<SelectOption> BuildSelectOptions(
        string selectOptions,
        IEnumerable<SelectOption>? existingOptions = null)
    {
        var existingByLabel = (existingOptions ?? Enumerable.Empty<SelectOption>())
            .GroupBy(option => option.Label, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => new Queue<SelectOption>(group),
                StringComparer.Ordinal);

        return selectOptions
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(label =>
            {
                if (existingByLabel.TryGetValue(label, out var matches) && matches.TryDequeue(out var existingOption))
                {
                    return new SelectOption { Id = existingOption.Id, Label = label };
                }

                return new SelectOption { Label = label };
            })
            .ToList();
    }
}
