using System.Net;
using System.Text.Json;
using FluentAssertions;
using PaperlessMCP.Tests.Fixtures;
using RichardSzalay.MockHttp;
using PaperlessMCP.Tools;
using Xunit;

namespace PaperlessMCP.Tests.Tools;

public class DocumentToolsTests : IDisposable
{
    private readonly MockHttpClientFactory _factory;

    public DocumentToolsTests()
    {
        _factory = new MockHttpClientFactory();
    }

    public void Dispose()
    {
        _factory.Dispose();
    }

    #region Search Tests

    [Fact]
    public async Task Search_WithQuery_ReturnsResults()
    {
        // Arrange
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .Respond("application/json", TestFixtures.Documents.CreateSearchResultsJson(5));

        // Act
        var result = await DocumentTools.Search(_factory.Client, query: "invoice");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetArrayLength().Should().Be(5);
        json.RootElement.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(5);
    }

    [Fact]
    public async Task Search_WithPagination_IncludesMetadata()
    {
        // Arrange
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .Respond("application/json", TestFixtures.Documents.CreateSearchResultsJson(50));

        // Act
        var result = await DocumentTools.Search(_factory.Client, page: 2, pageSize: 10);

        // Assert
        var json = JsonDocument.Parse(result);
        var meta = json.RootElement.GetProperty("meta");
        meta.GetProperty("page").GetInt32().Should().Be(2);
        meta.GetProperty("page_size").GetInt32().Should().Be(10);
    }

    [Fact]
    public async Task Search_WithFilters_PassesFiltersCorrectly()
    {
        // Arrange
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .Respond("application/json", TestFixtures.Documents.CreateSearchResultsJson(2));

        // Act
        var result = await DocumentTools.Search(
            _factory.Client,
            query: "test",
            tags: "1,2",
            correspondent: 3,
            documentType: 4,
            createdAfter: "2024-01-01",
            createdBefore: "2024-12-31"
        );

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Search_WithCustomFieldQuery_ForwardsQueryToPaperless()
    {
        // Arrange
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .With(request => System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["custom_field_query"]
                == """["Invoice Number","icontains","INV-2024"]""")
            .Respond("application/json", TestFixtures.Documents.CreateSearchResultsJson(3));

        // Act
        var result = await DocumentTools.Search(
            _factory.Client,
            customFieldQuery: """["Invoice Number","icontains","INV-2024"]""");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue("because response was {0}", result);
        json.RootElement.GetProperty("result").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task Search_WithCorrespondentAndNoteUserObject_ReturnsDocuments()
    {
        // Arrange
        string? requestedPathAndQuery = null;
        const string responseJson = """
            {
              "count": 1,
              "next": null,
              "previous": null,
              "results": [
                {
                  "id": 42,
                  "correspondent": 17,
                  "document_type": 1,
                  "storage_path": null,
                  "title": "Corsair Invoice",
                  "content": "Corsair",
                  "tags": [],
                  "created": "2026-06-01",
                  "created_date": "2026-06-01",
                  "modified": "2026-06-02T10:00:00Z",
                  "added": "2026-06-02T10:00:00Z",
                  "archive_serial_number": null,
                  "original_file_name": "corsair.pdf",
                  "archived_file_name": null,
                  "owner": 1,
                  "custom_fields": [],
                  "notes": [
                    {
                      "id": 9,
                      "note": "Reviewed",
                      "created": "2026-06-02T11:00:00Z",
                      "user": {
                        "id": 2,
                        "username": "alice",
                        "first_name": "Alice",
                        "last_name": "Doe"
                      }
                    }
                  ]
                }
              ]
            }
            """;

        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .With(request =>
            {
                requestedPathAndQuery = request.RequestUri?.PathAndQuery;
                return true;
            })
            .Respond("application/json", responseJson);

        // Act
        var result = await DocumentTools.Search(_factory.Client, correspondent: 17);

        // Assert
        requestedPathAndQuery.Should().Be("/api/documents/?correspondent__id=17&page=1&page_size=25");
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(1);
        json.RootElement.GetProperty("result").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Search_WhenPaperlessResponseIsIncompatible_ReturnsUpstreamError()
    {
        // Arrange
        const string responseJson = """
            {
              "count": 1,
              "next": null,
              "previous": null,
              "results": [
                {
                  "id": "not-an-integer",
                  "title": "Invalid document shape"
                }
              ]
            }
            """;

        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .Respond("application/json", responseJson);

        // Act
        var result = await DocumentTools.Search(_factory.Client, correspondent: 17);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("UPSTREAM_ERROR");
        json.RootElement.GetProperty("error")
            .GetProperty("details")
            .GetProperty("status_code")
            .GetInt32()
            .Should().Be(502);
    }

    [Fact]
    public async Task Search_ByDefault_ExcludesContent()
    {
        // Arrange
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .Respond("application/json", TestFixtures.Documents.CreateSearchResultsJson(2));

        // Act
        var result = await DocumentTools.Search(_factory.Client, query: "test");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();

        var results = json.RootElement.GetProperty("result");
        results.GetArrayLength().Should().Be(2);

        // Content should be null when includeContent is false (default)
        foreach (var doc in results.EnumerateArray())
        {
            doc.GetProperty("content").ValueKind.Should().Be(JsonValueKind.Null);
        }
    }

    [Fact]
    public async Task Search_WithIncludeContent_ReturnsContent()
    {
        // Arrange
        var longContent = TestFixtures.Documents.CreateLongContent(1000);
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .Respond("application/json", TestFixtures.Documents.CreateSearchResultsJson(2, longContent));

        // Act
        var result = await DocumentTools.Search(
            _factory.Client,
            query: "test",
            includeContent: true,
            contentMaxLength: 0); // Unlimited

        // Assert
        var json = JsonDocument.Parse(result);
        var results = json.RootElement.GetProperty("result");

        foreach (var doc in results.EnumerateArray())
        {
            var content = doc.GetProperty("content").GetString();
            content.Should().NotBeNullOrEmpty();
            content.Should().Be(longContent);
        }
    }

    [Fact]
    public async Task Search_WithContentMaxLength_TruncatesContent()
    {
        // Arrange
        var longContent = TestFixtures.Documents.CreateLongContent(1000);
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .Respond("application/json", TestFixtures.Documents.CreateSearchResultsJson(2, longContent));

        // Act
        var result = await DocumentTools.Search(
            _factory.Client,
            query: "test",
            includeContent: true,
            contentMaxLength: 100);

        // Assert
        var json = JsonDocument.Parse(result);
        var results = json.RootElement.GetProperty("result");

        foreach (var doc in results.EnumerateArray())
        {
            var content = doc.GetProperty("content").GetString();
            content.Should().NotBeNullOrEmpty();
            content!.Length.Should().Be(103); // 100 chars + "..."
            content.Should().EndWith("...");
        }
    }

    [Fact]
    public async Task Search_ReturnsDocumentSummaryFields()
    {
        // Arrange
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/*")
            .Respond("application/json", TestFixtures.Documents.CreateSearchResultsJson(1));

        // Act
        var result = await DocumentTools.Search(_factory.Client, query: "test");

        // Assert
        var json = JsonDocument.Parse(result);
        var doc = json.RootElement.GetProperty("result")[0];

        // DocumentSummary fields should be present
        doc.GetProperty("id").GetInt32().Should().BeGreaterThan(0);
        doc.GetProperty("title").GetString().Should().NotBeNullOrEmpty();
        doc.GetProperty("correspondent").ValueKind.Should().NotBe(JsonValueKind.Undefined);
        doc.GetProperty("document_type").ValueKind.Should().NotBe(JsonValueKind.Undefined);
        doc.GetProperty("tags").GetArrayLength().Should().BeGreaterThanOrEqualTo(0);
        doc.GetProperty("created").ValueKind.Should().NotBe(JsonValueKind.Undefined);

        // SearchHit should be present
        doc.GetProperty("__search_hit__").GetProperty("score").GetDouble().Should().BeGreaterThan(0);
    }

    #endregion

    #region Get Tests

    [Fact]
    public async Task Get_WhenDocumentExists_ReturnsDocument()
    {
        // Arrange
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Invoice"));

        // Act
        var result = await DocumentTools.Get(_factory.Client, 1);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("id").GetInt32().Should().Be(1);
        json.RootElement.GetProperty("result").GetProperty("title").GetString().Should().Be("Test Invoice");
    }

    [Fact]
    public async Task Get_WithFullPerms_ExposesViewAndChangeGrants()
    {
        _factory.SetupGet("api/documents/1/?full_perms=true",
            """{"id":1,"title":"Invoice","owner":2,"permissions":{"view":{"users":[2],"groups":[3]},"change":{"users":[],"groups":[4]}}}""");

        var result = await DocumentTools.Get(_factory.Client, 1, fullPerms: true);

        using var json = JsonDocument.Parse(result);
        var document = json.RootElement.GetProperty("result");
        document.GetProperty("owner").GetInt32().Should().Be(2);
        document.GetProperty("permissions").GetProperty("view").GetProperty("groups")[0]
            .GetInt32().Should().Be(3);
        document.GetProperty("permissions").GetProperty("change").GetProperty("groups")[0]
            .GetInt32().Should().Be(4);
    }

    [Fact]
    public async Task Search_WithFullPerms_ExposesGrantsInSummaries()
    {
        _factory.MockHandler
            .When(HttpMethod.Get, "https://paperless.example.com/api/documents/?page=1&page_size=25&full_perms=true")
            .Respond("application/json",
                """{"count":1,"results":[{"id":1,"title":"Invoice","owner":2,"permissions":{"view":{"users":[2],"groups":[3]},"change":{"users":[],"groups":[]}}}]}""");

        var result = await DocumentTools.Search(_factory.Client, fullPerms: true);

        using var json = JsonDocument.Parse(result);
        var document = json.RootElement.GetProperty("result")[0];
        document.GetProperty("owner").GetInt32().Should().Be(2);
        document.GetProperty("permissions").GetProperty("view").GetProperty("groups")[0]
            .GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task Get_WhenDocumentNotFound_ReturnsError()
    {
        // Arrange
        _factory.SetupGetWithStatus("api/documents/999/", HttpStatusCode.NotFound);

        // Act
        var result = await DocumentTools.Get(_factory.Client, 999);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("NOT_FOUND");
    }

    #endregion

    #region Download Tests

    [Fact]
    public async Task Download_WhenDocumentExists_ReturnsDownloadUrls()
    {
        // Arrange
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));

        // Act
        var result = await DocumentTools.Download(_factory.Client, 1);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();

        var downloadResult = json.RootElement.GetProperty("result");
        downloadResult.GetProperty("download_url").GetString().Should().Contain("/api/documents/1/download/");
        downloadResult.GetProperty("preview_url").GetString().Should().Contain("/api/documents/1/preview/");
        downloadResult.GetProperty("thumbnail_url").GetString().Should().Contain("/api/documents/1/thumb/");
    }

    [Fact]
    public async Task Preview_WhenDocumentExists_ReturnsPreviewUrl()
    {
        // Arrange
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));

        // Act
        var result = await DocumentTools.Preview(_factory.Client, 1);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("preview_url").GetString()
            .Should().Contain("/api/documents/1/preview/");
    }

    [Fact]
    public async Task Thumbnail_WhenDocumentExists_ReturnsThumbnailUrl()
    {
        // Arrange
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));

        // Act
        var result = await DocumentTools.Thumbnail(_factory.Client, 1);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("thumbnail_url").GetString()
            .Should().Contain("/api/documents/1/thumb/");
    }

    #endregion

    #region Export / base64 Tests

    private static readonly byte[] FakePdfBytes = "%PDF-1.4 fake body"u8.ToArray();

    private void SetupDownloadBytes(int id, byte[] bytes, string mediaType = "application/pdf")
        => SetupDownloadResponse($"{_factory.Options.BaseUrl}/api/documents/{id}/download/", bytes, mediaType);

    private void SetupDownloadResponse(
        string url,
        byte[] bytes,
        string mediaType = "application/pdf",
        string? dispositionFileName = null,
        bool sendContentLength = true)
    {
        _factory.MockHandler
            .When(HttpMethod.Get, url)
            .Respond(_ =>
            {
                var content = new ByteArrayContent(bytes);
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
                if (dispositionFileName != null)
                {
                    content.Headers.ContentDisposition =
                        new System.Net.Http.Headers.ContentDispositionHeaderValue("attachment")
                        {
                            FileName = dispositionFileName
                        };
                }

                if (!sendContentLength)
                {
                    content.Headers.ContentLength = null;
                }

                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            });
    }

    private static string NewOutboxDir() =>
        Path.Combine(Path.GetTempPath(), "pmcp-outbox-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExportToOutbox_WhenDocumentExists_WritesFileAndReturnsPath()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), "pmcp-outbox-" + Guid.NewGuid().ToString("N"));
        _factory.Options.OutboxDirectory = tempDir;
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadBytes(1, FakePdfBytes);

        try
        {
            // Act
            var result = await DocumentTools.ExportToOutbox(_factory.Client, 1);

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
            var res = json.RootElement.GetProperty("result");
            // original=false serves the archived PDF, so the export is named after the
            // archived file, plus the document id so two documents whose file has the same
            // name cannot overwrite each other.
            res.GetProperty("filename").GetString().Should().Be("test_document_archived_1.pdf");
            res.GetProperty("mime_type").GetString().Should().Be("application/pdf");
            res.GetProperty("size_bytes").GetInt32().Should().Be(FakePdfBytes.Length);

            var path = res.GetProperty("path").GetString();
            path.Should().NotBeNull();
            File.Exists(path).Should().BeTrue();
            (await File.ReadAllBytesAsync(path!)).Should().Equal(FakePdfBytes);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToOutbox_WhenDocumentNotFound_ReturnsNotFound()
    {
        // Arrange
        _factory.SetupGetWithStatus("api/documents/999/", HttpStatusCode.NotFound);

        // Act
        var result = await DocumentTools.ExportToOutbox(_factory.Client, 999);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task ExportToOutbox_WithTraversalFilename_StaysInsideOutbox()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), "pmcp-outbox-" + Guid.NewGuid().ToString("N"));
        _factory.Options.OutboxDirectory = tempDir;
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadBytes(1, FakePdfBytes);

        try
        {
            // Act
            var result = await DocumentTools.ExportToOutbox(_factory.Client, 1, filename: "../../evil.pdf");

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
            var res = json.RootElement.GetProperty("result");
            res.GetProperty("filename").GetString().Should().Be("evil.pdf");
            var path = res.GetProperty("path").GetString()!;
            Path.GetDirectoryName(Path.GetFullPath(path)).Should().Be(Path.GetFullPath(tempDir));
            File.Exists(path).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToOutbox_WhenArchivedFileIsServed_DoesNotNameItAfterTheOriginal()
    {
        // Arrange: a scan with no archived file name of its own. original=false still serves the
        // archived PDF, so naming the export page.jpg would hand the next tool a file whose
        // extension lies about its content.
        var tempDir = NewOutboxDir();
        _factory.Options.OutboxDirectory = tempDir;
        var document = TestFixtures.Documents.CreateDocument(1, "Scan") with
        {
            OriginalFileName = "page.jpg",
            ArchivedFileName = null
        };
        _factory.SetupGet("api/documents/1/", JsonSerializer.Serialize(document));
        SetupDownloadBytes(1, FakePdfBytes);

        try
        {
            // Act
            var result = await DocumentTools.ExportToOutbox(_factory.Client, 1);

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
            json.RootElement.GetProperty("result").GetProperty("filename").GetString()
                .Should().Be("page_1.pdf");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToOutbox_WhenOriginalRequested_KeepsTheOriginalExtension()
    {
        // Arrange
        var tempDir = NewOutboxDir();
        _factory.Options.OutboxDirectory = tempDir;
        var document = TestFixtures.Documents.CreateDocument(1, "Scan") with
        {
            OriginalFileName = "page.jpg",
            ArchivedFileName = null
        };
        _factory.SetupGet("api/documents/1/", JsonSerializer.Serialize(document));
        SetupDownloadResponse(
            $"{_factory.Options.BaseUrl}/api/documents/1/download/?original=true",
            FakePdfBytes,
            mediaType: "image/jpeg");

        try
        {
            // Act
            var result = await DocumentTools.ExportToOutbox(_factory.Client, 1, original: true);

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
            json.RootElement.GetProperty("result").GetProperty("filename").GetString()
                .Should().Be("page_1.jpg");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToOutbox_PrefersTheFileNameTheServerReports()
    {
        // Arrange: Content-Disposition describes the bytes actually being sent, so it outranks
        // anything stored on the document record.
        var tempDir = NewOutboxDir();
        _factory.Options.OutboxDirectory = tempDir;
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadResponse(
            $"{_factory.Options.BaseUrl}/api/documents/1/download/",
            FakePdfBytes,
            dispositionFileName: "scan-2026.pdf");

        try
        {
            // Act
            var result = await DocumentTools.ExportToOutbox(_factory.Client, 1);

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
            json.RootElement.GetProperty("result").GetProperty("filename").GetString()
                .Should().Be("scan-2026_1.pdf");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToOutbox_ForTwoDocumentsWithTheSameFileName_KeepsBothFiles()
    {
        // Arrange: both documents carry the same file name, which used to mean the second export
        // silently replaced the first and the first result then pointed at the wrong document.
        var tempDir = NewOutboxDir();
        _factory.Options.OutboxDirectory = tempDir;
        var second = "%PDF-1.4 second body"u8.ToArray();
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "First"));
        _factory.SetupGet("api/documents/2/", TestFixtures.Documents.CreateDocumentJson(2, "Second"));
        SetupDownloadBytes(1, FakePdfBytes);
        SetupDownloadBytes(2, second);

        try
        {
            // Act
            var firstResult = await DocumentTools.ExportToOutbox(_factory.Client, 1);
            var secondResult = await DocumentTools.ExportToOutbox(_factory.Client, 2);

            // Assert
            var firstPath = JsonDocument.Parse(firstResult).RootElement
                .GetProperty("result").GetProperty("path").GetString()!;
            var secondPath = JsonDocument.Parse(secondResult).RootElement
                .GetProperty("result").GetProperty("path").GetString()!;

            secondPath.Should().NotBe(firstPath);
            (await File.ReadAllBytesAsync(firstPath)).Should().Equal(FakePdfBytes,
                "the first export must survive the second");
            (await File.ReadAllBytesAsync(secondPath)).Should().Equal(second);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToOutbox_WhenDestinationIsASymlink_ReplacesTheLinkInsteadOfWritingThroughIt()
    {
        // Arrange: the outbox is a shared volume, so another writer can plant a symlink at the
        // path we are about to write. Writing through it would let them pick a file for this
        // process (running as root by default) to truncate.
        var tempDir = NewOutboxDir();
        var outsideDir = NewOutboxDir();
        _factory.Options.OutboxDirectory = tempDir;
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(outsideDir);
        var victim = Path.Combine(outsideDir, "victim.txt");
        await File.WriteAllTextAsync(victim, "do not touch");
        var destination = Path.Combine(tempDir, "test_document_archived_1.pdf");
        File.CreateSymbolicLink(destination, victim);

        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadBytes(1, FakePdfBytes);

        try
        {
            // Act
            var result = await DocumentTools.ExportToOutbox(_factory.Client, 1);

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
            (await File.ReadAllTextAsync(victim)).Should().Be("do not touch",
                "the export must not be written through the symlink");
            new FileInfo(destination).LinkTarget.Should().BeNull("the link itself must be replaced");
            (await File.ReadAllBytesAsync(destination)).Should().Equal(FakePdfBytes);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            if (Directory.Exists(outsideDir)) Directory.Delete(outsideDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToOutbox_LeavesNoPartialFileBehind_WhenTheDownloadSucceeds()
    {
        // Arrange: the write goes through a temporary file, which must not be left in the outbox
        // for the other side of the volume to find.
        var tempDir = NewOutboxDir();
        _factory.Options.OutboxDirectory = tempDir;
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadBytes(1, FakePdfBytes);

        try
        {
            // Act
            await DocumentTools.ExportToOutbox(_factory.Client, 1);

            // Assert
            Directory.GetFiles(tempDir).Should().HaveCount(1);
            Directory.GetFiles(tempDir, "*.part").Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Download_WithReturnBase64_WhenTooLarge_StopsReadingAtTheCap()
    {
        // Arrange: a body that throws once read past the cap. Rejecting an over-large file must
        // not require buffering it first, which is what made this an OOM risk.
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        _factory.MockHandler
            .When(HttpMethod.Get, $"{_factory.Options.BaseUrl}/api/documents/1/download/")
            .Respond(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new ThrowPastLimitStream(MaxInlineBase64BytesForTests + 1))
            });

        // Act
        var result = await DocumentTools.Download(_factory.Client, 1, returnBase64: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION",
            "one byte past the cap is all it takes to know the file is too large");
    }

    [Fact]
    public async Task Download_WithReturnBase64_WhenTheBodyStalls_FailsInsteadOfPinningTheRequest()
    {
        // Arrange: HttpClient.Timeout stops applying once the response headers are in, so a body
        // that goes quiet would hold this request open for as long as the connection lasts.
        _factory.HttpClient.Timeout = TimeSpan.FromMilliseconds(250);
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        _factory.MockHandler
            .When(HttpMethod.Get, $"{_factory.Options.BaseUrl}/api/documents/1/download/")
            .Respond(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StallingStream())
            });

        // Act
        var download = DocumentTools.Download(_factory.Client, 1, returnBase64: true);
        var finished = await Task.WhenAny(download, Task.Delay(TimeSpan.FromSeconds(10)));

        // Assert
        finished.Should().BeSameAs(download, "a stalled body read must be abandoned, not awaited forever");
        var json = JsonDocument.Parse(await download);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("UPSTREAM_ERROR");
    }


    [Fact]
    public async Task Download_WithReturnBase64_WhenTooLargeAndSizeUnknown_StillReturnsValidationError()
    {
        // Arrange: no Content-Length, so the cap cannot be enforced from the header. The read
        // itself must be bounded instead.
        var bigBytes = new byte[13 * 1024];
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadResponse(
            $"{_factory.Options.BaseUrl}/api/documents/1/download/",
            bigBytes,
            sendContentLength: false);

        // Act
        var result = await DocumentTools.Download(_factory.Client, 1, returnBase64: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }


    [Fact]
    public async Task Download_WithReturnBase64_WhenSmall_ReturnsContent()
    {
        // Arrange
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadBytes(1, FakePdfBytes);

        // Act
        var result = await DocumentTools.Download(_factory.Client, 1, returnBase64: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        var res = json.RootElement.GetProperty("result");
        res.GetProperty("mime_type").GetString().Should().Be("application/pdf");
        res.GetProperty("size_bytes").GetInt32().Should().Be(FakePdfBytes.Length);
        Convert.FromBase64String(res.GetProperty("content_base64").GetString()!).Should().Equal(FakePdfBytes);
    }

    [Theory]
    [InlineData(20 * 1024, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public async Task Download_WithReturnBase64_UsesConfiguredLimit(int configuredLimit, bool expectedSuccess)
    {
        _factory.Options.MaxInlineBase64Bytes = configuredLimit;
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadBytes(1, new byte[13 * 1024]);

        var result = await DocumentTools.Download(_factory.Client, 1, returnBase64: true);

        var response = JsonDocument.Parse(result).RootElement;
        response.GetProperty("ok").GetBoolean().Should().Be(expectedSuccess);
        if (!expectedSuccess)
            response.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    [Fact]
    public async Task Download_WithReturnBase64_MaxIntLimit_DoesNotOverflow()
    {
        _factory.Options.MaxInlineBase64Bytes = int.MaxValue;
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadBytes(1, FakePdfBytes);

        var result = await DocumentTools.Download(_factory.Client, 1, returnBase64: true);

        JsonDocument.Parse(result).RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Download_WithReturnBase64_WhenTooLarge_ReturnsValidationError()
    {
        // Arrange
        var bigBytes = new byte[13 * 1024];
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Test Doc"));
        SetupDownloadBytes(1, bigBytes);

        // Act
        var result = await DocumentTools.Download(_factory.Client, 1, returnBase64: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    #endregion

    #region Upload Tests

    [Fact]
    public async Task Upload_WithValidBase64_ReturnsTaskId()
    {
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");

        // Act
        var result = await DocumentTools.Upload(
            _factory.Client,
            fileContent,
            "test.pdf",
            title: "Test Upload");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("task_id").GetString().Should().Be("task-uuid-12345");
    }

    [Fact]
    public async Task Upload_WithInvalidBase64_ReturnsValidationError()
    {
        // Act
        var result = await DocumentTools.Upload(
            _factory.Client,
            "not-valid-base64!!!",
            "test.pdf");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    [Fact]
    public async Task UploadFromPath_WhenFileNotFound_ReturnsError()
    {
        // Act
        var result = await DocumentTools.UploadFromPath(
            _factory.Client,
            "/nonexistent/path/to/file.pdf");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task UploadFromPath_WithRelativePath_ReturnsValidationError()
    {
        // Act
        var result = await DocumentTools.UploadFromPath(
            _factory.Client,
            "relative/path/to/file.pdf");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    [Fact]
    public async Task UploadFromPath_WithValidFile_ReturnsTaskId()
    {
        // Arrange
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempFile, "Test file content for upload");

            _factory.MockHandler
                .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
                .Respond("application/json", "\"task-uuid-from-path-12345\"");

            // Act
            var result = await DocumentTools.UploadFromPath(
                _factory.Client,
                tempFile,
                title: "Test Path Upload");

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
            json.RootElement.GetProperty("result").GetProperty("task_id").GetString().Should().Be("task-uuid-from-path-12345");
            json.RootElement.GetProperty("result").GetProperty("file_name").GetString().Should().NotBeNullOrEmpty();
            json.RootElement.GetProperty("result").GetProperty("file_size").GetInt64().Should().BeGreaterThan(0);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task UploadFromPath_ExpandsTildeToHome()
    {
        // This test verifies tilde expansion happens (even if file doesn't exist)
        // Act
        var result = await DocumentTools.UploadFromPath(
            _factory.Client,
            "~/nonexistent_test_file_12345.pdf");

        // Assert - Should try to find the file (and fail with NOT_FOUND, not VALIDATION)
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("NOT_FOUND");
    }

    #endregion

    #region Update Tests

    [Fact]
    public async Task Update_WhenSuccessful_ReturnsUpdatedDocument()
    {
        // Arrange
        _factory.SetupPatch("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Updated Title"));

        // Act
        var result = await DocumentTools.Update(_factory.Client, 1, title: "Updated Title");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("title").GetString().Should().Be("Updated Title");
    }

    [Theory]
    [InlineData(5)]
    [InlineData(-1)]
    public async Task Update_WithStoragePath_SetsOrClearsPath(int storagePath)
    {
        _factory.MockHandler
            .When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .WithJsonContent<JsonElement>(body => storagePath == -1
                ? body.GetProperty("storage_path").ValueKind == JsonValueKind.Null
                : body.GetProperty("storage_path").GetInt32() == storagePath)
            .Respond("application/json", TestFixtures.Documents.CreateDocumentJson(1, "Invoice"));

        using var json = JsonDocument.Parse(await DocumentTools.Update(_factory.Client, 1, storagePath: storagePath));

        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData("[19]", new[] { 19 })]
    [InlineData("\"19,20\"", new[] { 19, 20 })]
    [InlineData("[]", new int[0])]
    public async Task Update_WithTags_SendsAndReturnsRequestedTagIds(string tagsJson, int[] expectedTags)
    {
        string? requestBody = null;
        _factory.MockHandler
            .When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .With(request =>
            {
                requestBody = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", JsonSerializer.Serialize(
                TestFixtures.Documents.CreateDocument() with { Tags = expectedTags.ToList() }));

        var tags = JsonDocument.Parse(tagsJson).RootElement.Clone();
        var result = await DocumentTools.Update(_factory.Client, 1, tags: tags);

        requestBody.Should().NotBeNull();
        JsonDocument.Parse(requestBody!).RootElement.GetProperty("tags").EnumerateArray()
            .Select(tag => tag.GetInt32()).Should().Equal(expectedTags);
        var response = JsonDocument.Parse(result).RootElement;
        response.GetProperty("ok").GetBoolean().Should().BeTrue();
        response.GetProperty("result").GetProperty("tags").EnumerateArray()
            .Select(tag => tag.GetInt32()).Should().Equal(expectedTags);
    }

    [Theory]
    [InlineData("\"[19]\"")]
    [InlineData("\"19,bad\"")]
    [InlineData("[\"19\"]")]
    public async Task Update_WithInvalidTags_ReturnsValidationErrorWithoutPatching(string tagsJson)
    {
        var patch = _factory.MockHandler.When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .Respond("application/json", "{}");
        var tags = JsonDocument.Parse(tagsJson).RootElement.Clone();

        var result = await DocumentTools.Update(_factory.Client, 1, tags: tags);

        var response = JsonDocument.Parse(result).RootElement;
        response.GetProperty("ok").GetBoolean().Should().BeFalse();
        response.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
        _factory.MockHandler.GetMatchCount(patch).Should().Be(0);
    }

    [Fact]
    public async Task Update_WithEmptyTagString_OmitsTagsFromPatch()
    {
        string? requestBody = null;
        _factory.MockHandler
            .When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .With(request =>
            {
                requestBody = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", TestFixtures.Documents.CreateDocumentJson());

        var tags = JsonDocument.Parse("\"\"").RootElement.Clone();
        var result = await DocumentTools.Update(_factory.Client, 1, tags: tags);

        JsonDocument.Parse(result).RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        JsonDocument.Parse(requestBody!).RootElement.TryGetProperty("tags", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Update_ByDefault_OmitsContentToSaveTokens()
    {
        // Arrange - fixture document carries full OCR content
        _factory.SetupPatch("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Updated Title"));

        // Act - default call (no includeContent)
        var result = await DocumentTools.Update(_factory.Client, 1, title: "Updated Title");

        // Assert - metadata present, content suppressed
        var json = JsonDocument.Parse(result);
        var resultElement = json.RootElement.GetProperty("result");
        resultElement.GetProperty("title").GetString().Should().Be("Updated Title");

        var hasContent = resultElement.TryGetProperty("content", out var content);
        (hasContent == false || string.IsNullOrEmpty(content.GetString()))
            .Should().BeTrue("update responses should not echo the full OCR content by default");
    }

    [Fact]
    public async Task Update_WithIncludeContent_ReturnsFullContent()
    {
        // Arrange
        _factory.SetupPatch("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Updated Title"));

        // Act
        var result = await DocumentTools.Update(_factory.Client, 1, title: "Updated Title", includeContent: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("result").GetProperty("content").GetString()
            .Should().Be("This is test content for the document.");
    }

    [Fact]
    public async Task Update_WhenNotFound_ReturnsError()
    {
        // Arrange
        _factory.SetupPatchWithStatus("api/documents/999/", HttpStatusCode.NotFound);

        // Act
        var result = await DocumentTools.Update(_factory.Client, 999, title: "New Title");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Update_WhenBadRequest_ReturnsErrorWithDetails()
    {
        // Arrange
        var errorBody = """{"title": ["This field may not be blank."]}""";
        _factory.SetupPatchWithError("api/documents/1/", HttpStatusCode.BadRequest, errorBody);

        // Act
        var result = await DocumentTools.Update(_factory.Client, 1, title: "");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("UPSTREAM_ERROR");

        // Verify error details include status code and response body
        var details = json.RootElement.GetProperty("error").GetProperty("details");
        details.GetProperty("status_code").GetInt32().Should().Be(400);
        details.GetProperty("response_body").GetString().Should().Contain("This field may not be blank");
    }

    [Fact]
    public async Task Update_WhenForbidden_ReturnsErrorWithDetails()
    {
        // Arrange
        var errorBody = """{"detail": "You do not have permission to perform this action."}""";
        _factory.SetupPatchWithError("api/documents/1/", HttpStatusCode.Forbidden, errorBody);

        // Act
        var result = await DocumentTools.Update(_factory.Client, 1, title: "Updated");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("UPSTREAM_ERROR");

        var details = json.RootElement.GetProperty("error").GetProperty("details");
        details.GetProperty("status_code").GetInt32().Should().Be(403);
        details.GetProperty("response_body").GetString().Should().Contain("permission");
    }

    #endregion

    #region Permission Tests

    [Fact]
    public async Task SetPermissions_SendsOnlySpecifiedGrantLists()
    {
        _factory.MockHandler
            .When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .WithJsonContent<JsonElement>(json =>
                json.GetProperty("owner").GetInt32() == 5 &&
                json.GetProperty("set_permissions").GetProperty("view")
                    .GetProperty("users").GetArrayLength() == 0 &&
                !json.GetProperty("set_permissions").GetProperty("view").TryGetProperty("groups", out _) &&
                json.GetProperty("set_permissions").GetProperty("change")
                    .GetProperty("groups")[0].GetInt32() == 7 &&
                !json.GetProperty("set_permissions").GetProperty("change").TryGetProperty("users", out _))
            .Respond("application/json", TestFixtures.Documents.CreateDocumentJson(1, "Invoice"));

        var result = await DocumentTools.SetPermissions(_factory.Client, 1,
            owner: 5, viewUsers: [], changeGroups: [7]);

        using var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task SetPermissions_OwnerOnly_DoesNotSendGrantObject()
    {
        _factory.MockHandler
            .When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .WithJsonContent<JsonElement>(json =>
                json.GetProperty("owner").GetInt32() == 5 &&
                !json.TryGetProperty("set_permissions", out _))
            .Respond("application/json", TestFixtures.Documents.CreateDocumentJson(1, "Invoice"));

        var result = await DocumentTools.SetPermissions(_factory.Client, 1, owner: 5);

        using var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task SetPermissions_RejectsDuplicateIds()
    {
        var result = await DocumentTools.SetPermissions(_factory.Client, 1, viewUsers: [2, 2]);

        using var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    [Fact]
    public async Task SetPermissions_WhenForbidden_ReportsUpstreamError()
    {
        _factory.SetupPatchWithError("api/documents/1/", HttpStatusCode.Forbidden,
            """{"detail":"Permission denied"}""");

        var result = await DocumentTools.SetPermissions(_factory.Client, 1, viewGroups: [7]);

        using var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("details")
            .GetProperty("status_code").GetInt32().Should().Be(403);
    }

    #endregion

    #region Delete Tests

    [Fact]
    public async Task Delete_WithoutConfirmation_ReturnsDryRun()
    {
        // Arrange
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Doc to Delete"));

        // Act
        var result = await DocumentTools.Delete(_factory.Client, 1, confirm: false);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("CONFIRMATION_REQUIRED");
    }

    [Fact]
    public async Task Delete_WithConfirmation_DeletesDocument()
    {
        // Arrange
        _factory.SetupDelete("api/documents/1/", HttpStatusCode.NoContent);

        // Act
        var result = await DocumentTools.Delete(_factory.Client, 1, confirm: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("deleted").GetBoolean().Should().BeTrue();
    }

    #endregion

    #region Bulk Update Tests

    [Fact]
    public async Task BulkUpdate_WithDryRun_ReturnsPreview()
    {
        // Act
        var result = await DocumentTools.BulkUpdate(
            _factory.Client,
            documentIds: "1,2,3",
            operation: "add_tag",
            value: 5,
            dryRun: true,
            confirm: false);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("executed").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task BulkUpdate_WithConfirmation_ExecutesOperation()
    {
        // Arrange
        _factory.SetupPost("api/documents/bulk_edit/", "{}");

        // Act
        var result = await DocumentTools.BulkUpdate(
            _factory.Client,
            documentIds: "1,2,3",
            operation: "add_tag",
            value: 5,
            dryRun: false,
            confirm: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("executed").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task BulkUpdate_ModifyCustomFields_SendsValuesAndRemovals()
    {
        using var changes = JsonDocument.Parse("""{"add_custom_fields":{"5":"ABC","6":42},"remove_custom_fields":[7]}""");
        _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/bulk_edit/")
            .WithJsonContent<JsonElement>(json =>
                json.GetProperty("method").GetString() == "modify_custom_fields" &&
                json.GetProperty("documents").EnumerateArray().Select(id => id.GetInt32()).SequenceEqual([1, 2]) &&
                json.GetProperty("parameters").GetProperty("add_custom_fields").GetProperty("5").GetString() == "ABC" &&
                json.GetProperty("parameters").GetProperty("add_custom_fields").GetProperty("6").GetInt32() == 42 &&
                json.GetProperty("parameters").GetProperty("remove_custom_fields")[0].GetInt32() == 7)
            .Respond("application/json", "{}");

        var result = await DocumentTools.BulkUpdate(_factory.Client, "1,2", "modify_custom_fields",
            dryRun: false, confirm: true, customFields: changes.RootElement);

        JsonDocument.Parse(result).RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData("{\"add_custom_fields\":{\"5\":\"ABC\"}}", "add_custom_fields", "remove_custom_fields")]
    [InlineData("{\"remove_custom_fields\":[5]}", "remove_custom_fields", "add_custom_fields")]
    public async Task BulkUpdate_ModifyCustomFields_FillsMissingOperationWithEmptyValue(
        string json, string suppliedKey, string missingKey)
    {
        using var changes = JsonDocument.Parse(json);
        _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/bulk_edit/")
            .WithJsonContent<JsonElement>(body =>
                body.GetProperty("parameters").GetProperty(suppliedKey).ValueKind is JsonValueKind.Object or JsonValueKind.Array &&
                body.GetProperty("parameters").GetProperty(missingKey).GetRawText() ==
                    (missingKey == "add_custom_fields" ? "{}" : "[]"))
            .Respond("application/json", "{}");

        var result = await DocumentTools.BulkUpdate(_factory.Client, "1", "modify_custom_fields",
            dryRun: false, confirm: true, customFields: changes.RootElement);

        JsonDocument.Parse(result).RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"unknown\":[]}")]
    [InlineData("{\"remove_custom_fields\":{}}")]
    public async Task BulkUpdate_ModifyCustomFields_RejectsInvalidShape(string json)
    {
        using var changes = JsonDocument.Parse(json);

        var result = await DocumentTools.BulkUpdate(_factory.Client, "1", "modify_custom_fields",
            dryRun: false, confirm: true, customFields: changes.RootElement);

        JsonDocument.Parse(result).RootElement.GetProperty("error").GetProperty("code").GetString()
            .Should().Be("VALIDATION");
    }

    [Fact]
    public async Task BulkUpdate_OtherOperation_RejectsCustomFieldChanges()
    {
        using var changes = JsonDocument.Parse("""{"remove_custom_fields":[7]}""");

        var result = await DocumentTools.BulkUpdate(_factory.Client, "1", "add_tag",
            value: 5, dryRun: false, confirm: true, customFields: changes.RootElement);

        JsonDocument.Parse(result).RootElement.GetProperty("error").GetProperty("code").GetString()
            .Should().Be("VALIDATION");
    }

    [Fact]
    public async Task BulkUpdate_WhenUpstreamFails_ReturnsErrorDetails()
    {
        // Arrange
        const string errorBody = "{\"detail\":\"Invalid tag ID\"}";
        _factory.SetupPostWithError("api/documents/bulk_edit/", HttpStatusCode.BadRequest, errorBody);

        // Act
        var result = await DocumentTools.BulkUpdate(
            _factory.Client,
            documentIds: "1,2,3",
            operation: "add_tag",
            value: 999,
            dryRun: false,
            confirm: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("message").GetString()
            .Should().Contain("HTTP 400").And.Contain("Invalid tag ID");
    }

    [Fact]
    public async Task BulkUpdate_WithInvalidOperation_ReturnsValidationError()
    {
        // Act
        var result = await DocumentTools.BulkUpdate(
            _factory.Client,
            documentIds: "1,2,3",
            operation: "invalid_operation",
            dryRun: false,
            confirm: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    [Fact]
    public async Task BulkUpdate_WithEmptyIds_ReturnsValidationError()
    {
        // Act
        var result = await DocumentTools.BulkUpdate(
            _factory.Client,
            documentIds: "",
            operation: "add_tag",
            dryRun: false,
            confirm: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    #endregion

    #region Reprocess Tests

    [Fact]
    public async Task Reprocess_WithoutConfirmation_ReturnsDryRun()
    {
        // Arrange
        _factory.SetupGet("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Doc to Reprocess"));

        // Act
        var result = await DocumentTools.Reprocess(_factory.Client, 1, confirm: false);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("CONFIRMATION_REQUIRED");
    }

    [Fact]
    public async Task Reprocess_WithConfirmation_QueuesReprocessing()
    {
        // Arrange
        _factory.SetupPost("api/documents/bulk_edit/", "{}");

        // Act
        var result = await DocumentTools.Reprocess(_factory.Client, 1, confirm: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("status").GetString().Should().Be("queued");
    }

    [Fact]
    public async Task Reprocess_WhenUpstreamFails_ReturnsErrorDetails()
    {
        // Arrange
        const string errorBody = "{\"detail\":\"Document cannot be reprocessed\"}";
        _factory.SetupPostWithError("api/documents/bulk_edit/", HttpStatusCode.BadRequest, errorBody);

        // Act
        var result = await DocumentTools.Reprocess(_factory.Client, 1, confirm: true);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("message").GetString()
            .Should().Contain("HTTP 400").And.Contain("Document cannot be reprocessed");
    }

    #endregion

    #region Title Length Validation Tests

    // Paperless-ngx stores at most 127 characters of a document title: the model says
    // max_length=128, but the consumer does Document.objects.create(title=title[:127]),
    // and the upload serializer runs no length validation at all. A longer title is
    // therefore truncated silently while the API reports success. These tests pin the
    // boundary at 127 across all three write paths.

    private const int TitleLimit = 127;
    private static string TitleOfLength(int length) => new('A', length);

    [Fact]
    public async Task Upload_WithTitleAtLimit_Succeeds()
    {
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");

        // Act
        var result = await DocumentTools.Upload(
            _factory.Client,
            fileContent,
            "test.pdf",
            title: TitleOfLength(TitleLimit));

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("warnings").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Upload_WithTitleOverLimit_ReturnsValidationErrorAndSendsNothing()
    {
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        var upload = _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");

        // Act
        var result = await DocumentTools.Upload(
            _factory.Client,
            fileContent,
            "test.pdf",
            title: TitleOfLength(TitleLimit + 1));

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
        _factory.MockHandler.GetMatchCount(upload).Should().Be(0, "nothing may reach Paperless when the title is rejected");
    }

    [Fact]
    public async Task UploadFromPath_WithTitleAtLimit_Succeeds()
    {
        // Arrange
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempFile, "Test file content for upload");
            _factory.MockHandler
                .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
                .Respond("application/json", "\"task-uuid-12345\"");

            // Act
            var result = await DocumentTools.UploadFromPath(
                _factory.Client,
                tempFile,
                title: TitleOfLength(TitleLimit));

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
            json.RootElement.GetProperty("warnings").GetArrayLength().Should().Be(0);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task UploadFromPath_WithTitleOverLimit_ReturnsValidationErrorAndSendsNothing()
    {
        // Arrange
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempFile, "Test file content for upload");
            var upload = _factory.MockHandler
                .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
                .Respond("application/json", "\"task-uuid-12345\"");

            // Act
            var result = await DocumentTools.UploadFromPath(
                _factory.Client,
                tempFile,
                title: TitleOfLength(TitleLimit + 1));

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
            json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
            _factory.MockHandler.GetMatchCount(upload).Should().Be(0, "nothing may reach Paperless when the title is rejected");
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task UploadFromPath_WithDerivedTitleOverLimit_ReturnsValidationError()
    {
        // A title derived from an over-long file name is just as vulnerable to silent
        // truncation as one passed explicitly, so it must be rejected too.
        // Arrange
        var longName = TitleOfLength(TitleLimit + 1) + ".pdf";
        var tempFile = Path.Combine(Path.GetTempPath(), longName);
        try
        {
            await File.WriteAllTextAsync(tempFile, "Test file content for upload");

            // Act
            var result = await DocumentTools.UploadFromPath(_factory.Client, tempFile);

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
            json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task Update_WithTitleAtLimit_Succeeds()
    {
        // Arrange
        var title = TitleOfLength(TitleLimit);
        _factory.SetupPatch("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, title));

        // Act
        var result = await DocumentTools.Update(_factory.Client, 1, title: title);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("result").GetProperty("title").GetString().Should().Be(title);
    }

    [Theory]
    [InlineData("correspondent", "correspondent")]
    [InlineData("documentType", "document_type")]
    [InlineData("storagePath", "storage_path")]
    public async Task Update_WithMinusOne_SendsExplicitNullForThatFieldOnly(string toolArg, string wireField)
    {
        // Arrange
        string? capturedBody = null;
        _factory.MockHandler
            .When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .With(req =>
            {
                capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", TestFixtures.Documents.CreateDocumentJson(1, "Doc"));

        // Act
        var result = await DocumentTools.Update(
            _factory.Client, 1,
            correspondent: toolArg == "correspondent" ? -1 : null,
            documentType: toolArg == "documentType" ? -1 : null,
            storagePath: toolArg == "storagePath" ? -1 : null);

        // Assert
        JsonDocument.Parse(result).RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        capturedBody.Should().Be($"{{\"{wireField}\":null}}");
    }

    [Fact]
    public async Task Update_WithMinusOneOnAllThree_SendsThreeNullsAndKeepsOtherFields()
    {
        // Arrange
        string? capturedBody = null;
        _factory.MockHandler
            .When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .With(req =>
            {
                capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", TestFixtures.Documents.CreateDocumentJson(1, "New"));

        // Act
        await DocumentTools.Update(_factory.Client, 1, title: "New", correspondent: -1, documentType: -1, storagePath: -1);

        // Assert
        using var body = JsonDocument.Parse(capturedBody!);
        var root = body.RootElement;
        root.GetProperty("title").GetString().Should().Be("New");
        root.GetProperty("correspondent").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("document_type").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("storage_path").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Update_WithPositiveIds_StillSendsTheIds()
    {
        // Arrange
        string? capturedBody = null;
        _factory.MockHandler
            .When(HttpMethod.Patch, "https://paperless.example.com/api/documents/1/")
            .With(req =>
            {
                capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", TestFixtures.Documents.CreateDocumentJson(1, "Doc"));

        // Act
        await DocumentTools.Update(_factory.Client, 1, correspondent: 7, documentType: 8, storagePath: 9);

        // Assert
        capturedBody.Should().Be("{\"correspondent\":7,\"document_type\":8,\"storage_path\":9}");
    }

    [Fact]
    public async Task Update_WithTitleOverLimit_ReturnsValidationErrorAndSendsNothing()
    {
        // Arrange
        var patch = _factory.SetupPatch("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "unused"));

        // Act
        var result = await DocumentTools.Update(_factory.Client, 1, title: TitleOfLength(TitleLimit + 1));

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
        _factory.MockHandler.GetMatchCount(patch).Should().Be(0, "the document must be left untouched when the title is rejected");
    }

    [Fact]
    public async Task Update_WithTitleOverLimit_ErrorMessageNamesLimitAndActualLength()
    {
        // Act
        var result = await DocumentTools.Update(_factory.Client, 1, title: TitleOfLength(140));

        // Assert
        var json = JsonDocument.Parse(result);
        var message = json.RootElement.GetProperty("error").GetProperty("message").GetString();
        message.Should().Contain("140", "the caller needs to know how long their title actually was");
        message.Should().Contain("127", "the caller needs to know the limit");
    }

    [Fact]
    public async Task Update_WithNullTitle_IsNotRejected()
    {
        // A null title means "leave it alone" and must not trip the length check.
        // Arrange
        _factory.SetupPatch("api/documents/1/", TestFixtures.Documents.CreateDocumentJson(1, "Untouched"));

        // Act
        var result = await DocumentTools.Update(_factory.Client, 1, correspondent: 5);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    // --- Effective-title validation: null/empty titles fall back to the filename stem
    // (PaperlessClient omits null/empty titles from the request, so Paperless derives
    // the title from the file name server-side and truncates it just the same). ---

    [Fact]
    public async Task Upload_WithNullTitleAndShortFileName_Succeeds()
    {
        // Regression guard for the base64-null path: no title plus a short filename
        // must keep working exactly as before.
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");

        // Act
        var result = await DocumentTools.Upload(_factory.Client, fileContent, "test.pdf");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("warnings").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Upload_WithNullTitleAndOverlongFileNameStem_ReturnsValidationError()
    {
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        var upload = _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");
        var fileName = TitleOfLength(TitleLimit + 1) + ".pdf";

        // Act
        var result = await DocumentTools.Upload(_factory.Client, fileContent, fileName);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
        _factory.MockHandler.GetMatchCount(upload).Should().Be(0, "nothing may reach Paperless when the derived title is rejected");
    }

    [Fact]
    public async Task Upload_WithEmptyTitleAndOverlongFileNameStem_ReturnsValidationError()
    {
        // An empty title is omitted by PaperlessClient exactly like null, so it must
        // get the same filename fallback and the same rejection.
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        var fileName = TitleOfLength(TitleLimit + 1) + ".pdf";

        // Act
        var result = await DocumentTools.Upload(_factory.Client, fileContent, fileName, title: "");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
    }

    [Fact]
    public async Task UploadFromPath_WithEmptyTitleAndOverlongFileNameStem_ReturnsValidationError()
    {
        // Arrange
        var longName = TitleOfLength(TitleLimit + 1) + ".pdf";
        var tempFile = Path.Combine(Path.GetTempPath(), longName);
        try
        {
            await File.WriteAllTextAsync(tempFile, "Test file content for upload");

            // Act
            var result = await DocumentTools.UploadFromPath(_factory.Client, tempFile, title: "");

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
            json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task Upload_WithAstralTitleOf64CodePoints_Succeeds()
    {
        // End-to-end guard for code-point counting: 64 astral emoji are 128 UTF-16
        // units but only 64 code points; Paperless stores them intact, so the tool
        // must accept them.
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");
        var title = string.Concat(Enumerable.Repeat("\U0001F600", 64));
        title.Length.Should().Be(128, "precondition: astral emoji take two UTF-16 units each");

        // Act
        var result = await DocumentTools.Upload(_factory.Client, fileContent, "test.pdf", title: title);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("warnings").GetArrayLength().Should().Be(0);
    }


    // --- Long-dotfile regression: Path.GetFileNameWithoutExtension(".<128 chars>") is
    // empty, so the effective-title guard used to see an empty title and let the upload
    // through, while Paperless kept the whole dotfile name as the stem and truncated it
    // to 127. Both upload paths must reject it. ---

    [Fact]
    public async Task Upload_WithNullTitleAndOverlongDotfileName_ReturnsValidationError()
    {
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        var upload = _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");
        var fileName = "." + TitleOfLength(TitleLimit + 1);

        // Act
        var result = await DocumentTools.Upload(_factory.Client, fileContent, fileName);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
        _factory.MockHandler.GetMatchCount(upload).Should().Be(0, "nothing may reach Paperless when the derived title is rejected");
    }

    [Fact]
    public async Task Upload_WithNullTitleAndOverlongNameEndingInDot_ReturnsValidationError()
    {
        // 127 characters plus a trailing dot: .NET reports a safe 127-character stem,
        // but pathlib keeps the dot and Paperless stores 128 -> silent truncation.
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        var upload = _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");
        var fileName = TitleOfLength(TitleLimit) + ".";

        // Act
        var result = await DocumentTools.Upload(_factory.Client, fileContent, fileName);

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
        _factory.MockHandler.GetMatchCount(upload).Should().Be(0);
    }

    [Fact]
    public async Task Upload_WithNullTitleAndShortDotfileName_Succeeds()
    {
        // The guard must not overreach: an ordinary dotfile is a perfectly good title.
        // Arrange
        var fileContent = Convert.ToBase64String("Test file content"u8.ToArray());
        _factory.MockHandler
            .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
            .Respond("application/json", "\"task-uuid-12345\"");

        // Act
        var result = await DocumentTools.Upload(_factory.Client, fileContent, ".bashrc");

        // Assert
        var json = JsonDocument.Parse(result);
        json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("warnings").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task UploadFromPath_WithNullTitleAndOverlongDotfileName_ReturnsValidationError()
    {
        // Arrange
        var longDotfile = "." + TitleOfLength(TitleLimit + 1);
        var tempFile = Path.Combine(Path.GetTempPath(), longDotfile);
        try
        {
            await File.WriteAllTextAsync(tempFile, "Test file content for upload");
            var upload = _factory.MockHandler
                .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
                .Respond("application/json", "\"task-uuid-12345\"");

            // Act
            var result = await DocumentTools.UploadFromPath(_factory.Client, tempFile);

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
            json.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION");
            _factory.MockHandler.GetMatchCount(upload).Should().Be(0, "nothing may reach Paperless when the derived title is rejected");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task UploadFromPath_WithNullTitleAndShortDotfileName_Succeeds()
    {
        // Arrange
        var tempFile = Path.Combine(Path.GetTempPath(), ".paperlessmcp-dotfile-probe");
        try
        {
            await File.WriteAllTextAsync(tempFile, "Test file content for upload");
            _factory.MockHandler
                .When(HttpMethod.Post, "https://paperless.example.com/api/documents/post_document/")
                .Respond("application/json", "\"task-uuid-12345\"");

            // Act
            var result = await DocumentTools.UploadFromPath(_factory.Client, tempFile);

            // Assert
            var json = JsonDocument.Parse(result);
            json.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    #endregion
    private const int MaxInlineBase64BytesForTests = 12 * 1024;

    private abstract class TestBodyStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A response body that throws once more than <paramref name="allowed"/> bytes are read.</summary>
    private sealed class ThrowPastLimitStream(int allowed) : TestBodyStream
    {
        private int _served;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var chunk = Math.Min(buffer.Length, 4096);
            if (chunk == 0)
            {
                return ValueTask.FromResult(0);
            }

            _served += chunk;
            if (_served > allowed)
            {
                throw new IOException($"body read past {allowed} bytes");
            }

            buffer.Span[..chunk].Fill(0x25);
            return ValueTask.FromResult(chunk);
        }
    }

    /// <summary>A response body that sends one byte and then goes quiet forever.</summary>
    private sealed class StallingStream : TestBodyStream
    {
        private bool _sentFirstByte;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sentFirstByte && buffer.Length > 0)
            {
                _sentFirstByte = true;
                buffer.Span[0] = 0x25;
                return 1;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return 0;
        }
    }

}
