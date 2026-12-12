using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PaperlessMCP.Client;
using PaperlessMCP.Configuration;
using PaperlessMCP.Models.Correspondents;
using PaperlessMCP.Models.CustomFields;
using PaperlessMCP.Models.DocumentTypes;
using PaperlessMCP.Models.Documents;
using PaperlessMCP.Models.StoragePaths;
using PaperlessMCP.Models.Tags;
using PaperlessMCP.Tools;
using Xunit;

namespace PaperlessMCP.LiveTests;

public class PaperlessCompatibilityTests
{
    [Fact]
    public async Task ApiVersionAndMetadataOperationsWork()
    {
        using var http = await ConnectAsync();
        var client = CreateClient(http);

        using var response = await http.GetAsync("api/status/");
        response.EnsureSuccessStatusCode();
        Assert.True(int.Parse(response.Headers.GetValues("X-Api-Version").Single()) >=
                    int.Parse(PaperlessOptions.ApiVersion));

        var (online, version, error) = await client.PingAsync();
        Assert.True(online, error);
        Assert.StartsWith(Required("PAPERLESS_TEST_VERSION"), version);

        Assert.NotNull(await client.GetTagsAsync());
        Assert.NotNull(await client.GetCorrespondentsAsync());
        Assert.NotNull(await client.GetDocumentTypesAsync());
        Assert.NotNull(await client.GetStoragePathsAsync());
        Assert.NotNull(await client.GetCustomFieldsAsync());
        Assert.NotNull(await client.SearchDocumentsAsync());

        var usersList = await UserGroupTools.ListUsers(client);
        using (var usersResponse = JsonDocument.Parse(usersList))
        {
            Assert.True(usersResponse.RootElement.GetProperty("ok").GetBoolean(), usersList);
            Assert.Contains(usersResponse.RootElement.GetProperty("result").EnumerateArray(),
                user => user.GetProperty("username").GetString() == "admin");
        }

        var groupName = $"Compatibility group {Guid.NewGuid():N}";
        var groupId = await CreateGroupAsync(http, groupName);
        try
        {
            var groupsList = await UserGroupTools.ListGroups(client);
            using var groupsResponse = JsonDocument.Parse(groupsList);
            Assert.True(groupsResponse.RootElement.GetProperty("ok").GetBoolean(), groupsList);
            Assert.Contains(groupsResponse.RootElement.GetProperty("result").EnumerateArray(),
                group => group.GetProperty("id").GetInt32() == groupId &&
                         group.GetProperty("name").GetString() == groupName);
        }
        finally
        {
            using var groupDelete = await http.DeleteAsync($"api/groups/{groupId}/");
            groupDelete.EnsureSuccessStatusCode();
        }

        var name = $"Compatibility {Guid.NewGuid():N}";
        var tag = await client.CreateTagAsync(new TagCreateRequest { Name = name });
        Assert.NotNull(tag);
        try
        {
            Assert.Equal(name, (await client.GetTagAsync(tag.Id))?.Name);
            Assert.Equal(name + " updated", (await client.UpdateTagAsync(tag.Id,
                new TagUpdateRequest { Name = name + " updated" }))?.Name);
        }
        finally
        {
            Assert.True(await client.DeleteTagAsync(tag.Id));
        }

        var correspondent = await client.CreateCorrespondentAsync(new CorrespondentCreateRequest { Name = name });
        Assert.NotNull(correspondent);
        try
        {
            Assert.Equal(name, (await client.GetCorrespondentAsync(correspondent.Id))?.Name);
            Assert.Equal(name + " updated", (await client.UpdateCorrespondentAsync(correspondent.Id,
                new CorrespondentUpdateRequest { Name = name + " updated" }))?.Name);
        }
        finally
        {
            Assert.True(await client.DeleteCorrespondentAsync(correspondent.Id));
        }

        var documentType = await client.CreateDocumentTypeAsync(new DocumentTypeCreateRequest { Name = name });
        Assert.NotNull(documentType);
        try
        {
            Assert.Equal(name, (await client.GetDocumentTypeAsync(documentType.Id))?.Name);
            Assert.Equal(name + " updated", (await client.UpdateDocumentTypeAsync(documentType.Id,
                new DocumentTypeUpdateRequest { Name = name + " updated" }))?.Name);
        }
        finally
        {
            Assert.True(await client.DeleteDocumentTypeAsync(documentType.Id));
        }

        var storagePath = await client.CreateStoragePathAsync(new StoragePathCreateRequest
        {
            Name = name,
            Path = "compatibility/{title}"
        });
        Assert.NotNull(storagePath);
        try
        {
            Assert.Equal(name, (await client.GetStoragePathAsync(storagePath.Id))?.Name);
            Assert.Equal(name + " updated", (await client.UpdateStoragePathAsync(storagePath.Id,
                new StoragePathUpdateRequest { Name = name + " updated" }))?.Name);

            var createdWorkflow = await WorkflowTools.Create(client, name + " workflow",
                JsonSerializer.SerializeToElement(new[] { new { type = 3 } }),
                JsonSerializer.SerializeToElement(new[] { new { type = 1 } }));
            using var createdResponse = JsonDocument.Parse(createdWorkflow);
            Assert.True(createdResponse.RootElement.GetProperty("ok").GetBoolean(), createdWorkflow);
            var created = createdResponse.RootElement.GetProperty("result");
            var workflowId = created.GetProperty("id").GetInt32();
            var actionId = created.GetProperty("actions")[0].GetProperty("id").GetInt32();
            try
            {
                var listed = await WorkflowTools.List(client);
                using var listResponse = JsonDocument.Parse(listed);
                Assert.True(listResponse.RootElement.GetProperty("ok").GetBoolean(), listed);
                Assert.Contains(listResponse.RootElement.GetProperty("result").EnumerateArray(),
                    item => item.GetProperty("id").GetInt32() == workflowId);

                var updatedWorkflow = await WorkflowTools.Update(client, workflowId,
                    name: name + " fixed",
                    actions: JsonSerializer.SerializeToElement(new[]
                    {
                        new { id = actionId, type = 1, assign_storage_path = storagePath.Id }
                    }));
                using var updateResponse = JsonDocument.Parse(updatedWorkflow);
                Assert.True(updateResponse.RootElement.GetProperty("ok").GetBoolean(), updatedWorkflow);
                var fetched = await WorkflowTools.Get(client, workflowId);
                using var getResponse = JsonDocument.Parse(fetched);
                Assert.True(getResponse.RootElement.GetProperty("ok").GetBoolean(), fetched);
                var workflow = getResponse.RootElement.GetProperty("result");
                Assert.Equal(name + " fixed", workflow.GetProperty("name").GetString());
                Assert.False(workflow.GetProperty("enabled").GetBoolean());
                Assert.Equal(storagePath.Id, workflow.GetProperty("actions")[0]
                    .GetProperty("assign_storage_path").GetInt32());
            }
            finally
            {
                var deletedWorkflow = await WorkflowTools.Delete(client, workflowId, confirm: true);
                using var deleteResponse = JsonDocument.Parse(deletedWorkflow);
                Assert.True(deleteResponse.RootElement.GetProperty("ok").GetBoolean(), deletedWorkflow);
            }
        }
        finally
        {
            Assert.True(await client.DeleteStoragePathAsync(storagePath.Id));
        }

        var field = await client.CreateCustomFieldAsync(new CustomFieldCreateRequest
        {
            Name = name,
            DataType = CustomFieldDataType.String
        });
        Assert.NotNull(field);
        try
        {
            var listedFields = await CustomFieldTools.List(client);
            using var listResponse = JsonDocument.Parse(listedFields);
            Assert.True(listResponse.RootElement.GetProperty("ok").GetBoolean(), listedFields);
            Assert.Contains(listResponse.RootElement.GetProperty("result").EnumerateArray(),
                item => item.GetProperty("id").GetInt32() == field.Id);
            Assert.Equal(name, (await client.GetCustomFieldAsync(field.Id))?.Name);
            Assert.Equal(name + " updated", (await client.UpdateCustomFieldAsync(field.Id,
                new CustomFieldUpdateRequest { Name = name + " updated" }))?.Name);
        }
        finally
        {
            Assert.True(await client.DeleteCustomFieldAsync(field.Id));
        }
    }

    [Fact]
    public async Task DocumentOperationsWork()
    {
        using var http = await ConnectAsync();
        var client = CreateClient(http);
        var title = $"Compatibility {Guid.NewGuid():N}";
        var tag = await client.CreateTagAsync(new TagCreateRequest { Name = title });
        Assert.NotNull(tag);
        CustomField? field = null;
        CustomField? assignedField = null;
        int? documentId = null;
        int? permissionsGroupId = null;
        try
        {
            var taskId = await client.UploadDocumentAsync(CreatePdf(title), $"{Guid.NewGuid():N}.pdf",
                new DocumentUploadRequest { Title = title });
            Assert.False(string.IsNullOrWhiteSpace(taskId));

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            while (!timeout.IsCancellationRequested)
            {
                var documents = await client.SearchDocumentsAsync(cancellationToken: timeout.Token);
                documentId = documents.Results.FirstOrDefault(d => d.Title == title)?.Id;
                if (documentId.HasValue) break;
                await Task.Delay(TimeSpan.FromSeconds(2), timeout.Token);
            }
            Assert.True(documentId.HasValue, $"Paperless did not consume document {taskId}");

            var document = await client.GetDocumentAsync(documentId.Value);
            Assert.Equal(title, document?.Title);
            var updated = await client.UpdateDocumentAsync(documentId.Value,
                new DocumentUpdateRequest { Title = title + " updated", Tags = [tag.Id] });
            Assert.Equal(title + " updated", updated?.Title);
            Assert.Contains(tag.Id, updated!.Tags);
            Assert.Contains((await client.SearchDocumentsAsync(tags: [tag.Id])).Results,
                result => result.Id == documentId.Value);

            var users = await client.GetUsersAsync();
            Assert.True(users.IsSuccess, users.Error?.ToString());
            var adminId = Assert.Single(users.Value!.Results, user => user.Username == "admin").Id;
            permissionsGroupId = await CreateGroupAsync(http,
                $"Compatibility permissions {Guid.NewGuid():N}");

            var setView = await DocumentTools.SetPermissions(client, documentId.Value,
                owner: adminId, viewUsers: [adminId], viewGroups: [permissionsGroupId.Value]);
            using (var setViewResponse = JsonDocument.Parse(setView))
                Assert.True(setViewResponse.RootElement.GetProperty("ok").GetBoolean(), setView);
            var fullDocument = await client.GetDocumentAsync(documentId.Value, fullPerms: true);
            Assert.Contains(adminId, fullDocument!.Permissions!.View.Users);
            Assert.Contains(permissionsGroupId.Value, fullDocument.Permissions.View.Groups);

            var setChange = await DocumentTools.SetPermissions(client, documentId.Value,
                changeGroups: [permissionsGroupId.Value]);
            using (var setChangeResponse = JsonDocument.Parse(setChange))
                Assert.True(setChangeResponse.RootElement.GetProperty("ok").GetBoolean(), setChange);
            fullDocument = await client.GetDocumentAsync(documentId.Value, fullPerms: true);
            Assert.Contains(permissionsGroupId.Value, fullDocument!.Permissions!.View.Groups);
            Assert.Contains(permissionsGroupId.Value, fullDocument.Permissions.Change.Groups);

            var clearViewGroup = await DocumentTools.SetPermissions(client, documentId.Value, viewGroups: []);
            using (var clearViewResponse = JsonDocument.Parse(clearViewGroup))
                Assert.True(clearViewResponse.RootElement.GetProperty("ok").GetBoolean(), clearViewGroup);
            fullDocument = await client.GetDocumentAsync(documentId.Value, fullPerms: true);
            Assert.DoesNotContain(permissionsGroupId.Value, fullDocument!.Permissions!.View.Groups);
            Assert.Contains(adminId, fullDocument.Permissions.View.Users);
            Assert.Contains(permissionsGroupId.Value, fullDocument.Permissions.Change.Groups);

            var searchWithPerms = await DocumentTools.Search(client, fullPerms: true);
            using (var searchResponse = JsonDocument.Parse(searchWithPerms))
            {
                Assert.True(searchResponse.RootElement.GetProperty("ok").GetBoolean(), searchWithPerms);
                var match = Assert.Single(searchResponse.RootElement.GetProperty("result").EnumerateArray(),
                    item => item.GetProperty("id").GetInt32() == documentId.Value);
                Assert.Contains(match.GetProperty("permissions").GetProperty("change").GetProperty("groups")
                    .EnumerateArray(), group => group.GetInt32() == permissionsGroupId.Value);
            }

            var (file, fileError) = await client.OpenDocumentFileAsync(documentId.Value, original: true);
            Assert.True(file is not null, fileError);
            await using (file!)
            {
                var (bytes, exceeded) = await file.ReadAtMostAsync(1024 * 1024);
                Assert.False(exceeded);
                Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(bytes));
            }

            var (success, bulkError) = await client.BulkEditDocumentsAsync([documentId.Value],
                "remove_tag", new { tag = tag.Id });
            Assert.True(success, bulkError);
            using var bulkTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!bulkTimeout.IsCancellationRequested &&
                   (await client.GetDocumentAsync(documentId.Value, bulkTimeout.Token))?.Tags.Contains(tag.Id) == true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }
            Assert.DoesNotContain(tag.Id, (await client.GetDocumentAsync(documentId.Value))!.Tags);

            field = await client.CreateCustomFieldAsync(new CustomFieldCreateRequest
            {
                Name = title + " field",
                DataType = CustomFieldDataType.String
            });
            Assert.NotNull(field);
            var fieldsResult = await DocumentTools.BulkUpdate(client, documentId.Value.ToString(),
                "modify_custom_fields", dryRun: false, confirm: true,
                customFields: JsonSerializer.SerializeToElement(
                    new { add_custom_fields = new Dictionary<int, string> { [field.Id] = "bulk-value" } }));
            using var fieldsResponse = JsonDocument.Parse(fieldsResult);
            Assert.True(fieldsResponse.RootElement.GetProperty("ok").GetBoolean(), fieldsResult);
            using var fieldTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!fieldTimeout.IsCancellationRequested &&
                   !(await client.GetDocumentAsync(documentId.Value, fieldTimeout.Token))!.CustomFields
                       .Any(customField => customField.Field == field.Id && customField.Value?.ToString() == "bulk-value"))
            {
                await Task.Delay(TimeSpan.FromSeconds(1), fieldTimeout.Token);
            }
            Assert.Contains((await client.GetDocumentAsync(documentId.Value))!.CustomFields,
                customField => customField.Field == field.Id && customField.Value?.ToString() == "bulk-value");

            assignedField = await client.CreateCustomFieldAsync(new CustomFieldCreateRequest
            {
                Name = title + " assigned field",
                DataType = CustomFieldDataType.String
            });
            Assert.NotNull(assignedField);
            var assignment = await CustomFieldTools.Assign(client, documentId.Value, assignedField.Id, "assigned-value");
            using var assignmentResponse = JsonDocument.Parse(assignment);
            Assert.True(assignmentResponse.RootElement.GetProperty("ok").GetBoolean(), assignment);
            using var assignTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!assignTimeout.IsCancellationRequested &&
                   !(await client.GetDocumentAsync(documentId.Value, assignTimeout.Token))!.CustomFields
                       .Any(customField => customField.Field == assignedField.Id && customField.Value?.ToString() == "assigned-value"))
            {
                await Task.Delay(TimeSpan.FromSeconds(1), assignTimeout.Token);
            }
            var assignedDocument = (await client.GetDocumentAsync(documentId.Value))!;
            Assert.Contains(assignedDocument.CustomFields,
                customField => customField.Field == assignedField.Id && customField.Value?.ToString() == "assigned-value");
            Assert.Contains(assignedDocument.CustomFields,
                customField => customField.Field == field.Id && customField.Value?.ToString() == "bulk-value");
        }
        finally
        {
            if (documentId.HasValue)
            {
                // Paperless may briefly lock SQLite while finishing the async bulk edit.
                ApiResult<bool> deletion = default;
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    deletion = await client.DeleteDocumentWithResultAsync(documentId.Value);
                    if (deletion.IsSuccess || deletion.Error?.StatusCode != HttpStatusCode.BadRequest) break;
                    if (attempt < 9) await Task.Delay(TimeSpan.FromSeconds(1));
                }
                Assert.True(deletion.IsSuccess, deletion.Error?.ToString());
            }
            if (field is not null) Assert.True(await client.DeleteCustomFieldAsync(field.Id));
            if (assignedField is not null) Assert.True(await client.DeleteCustomFieldAsync(assignedField.Id));
            if (permissionsGroupId.HasValue)
            {
                using var groupDelete = await http.DeleteAsync($"api/groups/{permissionsGroupId.Value}/");
                groupDelete.EnsureSuccessStatusCode();
            }
            Assert.True(await client.DeleteTagAsync(tag.Id));
        }
    }

    private static PaperlessClient CreateClient(HttpClient http) => new(
        http,
        Options.Create(new PaperlessOptions { BaseUrl = Required("PAPERLESS_TEST_URL") }),
        NullLogger<PaperlessClient>.Instance);

    private static async Task<int> CreateGroupAsync(HttpClient http, string name)
    {
        using var body = new StringContent(JsonSerializer.Serialize(new
        {
            name,
            permissions = Array.Empty<string>()
        }), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("api/groups/", body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        using var group = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return group!.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<HttpClient> ConnectAsync()
    {
        var baseUrl = Required("PAPERLESS_TEST_URL").TrimEnd('/') + "/";
        using var bootstrap = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(5) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        string? lastError = null;
        while (!timeout.IsCancellationRequested)
        {
            try
            {
                using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["username"] = "admin",
                    ["password"] = "integration-test"
                });
                using var response = await bootstrap.PostAsync("api/token/", credentials, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    using var body = await response.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token);
                    var token = body!.RootElement.GetProperty("token").GetString();
                    Assert.False(string.IsNullOrWhiteSpace(token));
                    var options = Options.Create(new PaperlessOptions { BaseUrl = baseUrl, ApiToken = token! });
                    var http = new HttpClient(new PaperlessAuthHandler(options)
                    {
                        InnerHandler = new HttpClientHandler()
                    }) { BaseAddress = new Uri(baseUrl) };
                    http.DefaultRequestHeaders.Accept.ParseAdd(PaperlessOptions.ApiAcceptHeader);
                    return http;
                }
                lastError = $"HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(timeout.Token)}";
            }
            catch (HttpRequestException ex) { lastError = ex.Message; }
            catch (TaskCanceledException) when (!timeout.IsCancellationRequested) { lastError = "request timed out"; }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { break; }
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
        throw new TimeoutException($"Paperless {baseUrl} did not become ready: {lastError}");
    }

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"{name} is required");

    private static byte[] CreatePdf(string title)
    {
        var content = $"BT /F1 12 Tf 20 100 Td ({title}) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream"
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:0000000000} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
