using System.Text.Json;
using FluentAssertions;
using ModelContextProtocol.Protocol;
using RichardSzalay.MockHttp;
using ImmichMCP.Models.Assets;
using ImmichMCP.Tests.Fixtures;
using ImmichMCP.Tools;

namespace ImmichMCP.Tests.Tools;

/// <summary>
/// Tests for local paths, saving originals to disk, person-name filters and the search meta.
/// </summary>
public sealed class AgentFriendlyToolsTests : IDisposable
{
    private const string AssetId = "asset-1";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "immichmcp-tests-" + Guid.NewGuid().ToString("N"));

    public AgentFriendlyToolsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static Asset LibraryAsset(string fileName = "clip.mp4") =>
        TestFixtures.CreateAsset(id: AssetId, type: "VIDEO", originalFileName: fileName) with
        {
            OriginalPath = $"/data/library/alice/2026/{fileName}"
        };

    private static object SearchPayload(object[] items, string? nextPage) =>
        new { assets = new { total = items.Length, count = items.Length, items, nextPage } };

    [Fact]
    public async Task DownloadToPath_StreamsOriginalIntoAllowedFolder()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient(downloadDirs: _root);
        handler.When(HttpMethod.Get, $"*/assets/{AssetId}").Respond("application/json", TestFixtures.ToJson(LibraryAsset()));
        var bytes = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
        handler.When(HttpMethod.Get, $"*/assets/{AssetId}/original").Respond("video/mp4", new MemoryStream(bytes));

        var target = Path.Combine(_root, "sub");
        var json = await AssetTools.DownloadToPath(client, AssetId, target);

        using var doc = JsonDocument.Parse(json);
        doc.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue(json);
        var path = doc.RootElement.GetProperty("result").GetProperty("path").GetString();
        path.Should().Be(Path.Combine(target, "clip.mp4"));
        File.ReadAllBytes(path!).Should().Equal(bytes);
        File.Exists(path + ".part").Should().BeFalse();
    }

    [Fact]
    public async Task DownloadToPath_RefusesFolderOutsideAllowedDirs()
    {
        var (client, _) = MockHttpClientFactory.CreateMockClient(downloadDirs: _root);

        var json = await AssetTools.DownloadToPath(client, AssetId, _root + "/../elsewhere");

        json.Should().Contain("VALIDATION").And.Contain("allowed_dirs");
    }

    [Fact]
    public async Task DownloadToPath_IsDisabledWithoutDownloadDirs()
    {
        var (client, _) = MockHttpClientFactory.CreateMockClient();

        var json = await AssetTools.DownloadToPath(client, AssetId, _root);

        json.Should().Contain("DOWNLOAD_DIRS");
    }

    [Fact]
    public async Task DownloadToPath_DoesNotOverwriteByDefault()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient(downloadDirs: _root);
        handler.When(HttpMethod.Get, $"*/assets/{AssetId}").Respond("application/json", TestFixtures.ToJson(LibraryAsset()));
        File.WriteAllText(Path.Combine(_root, "clip.mp4"), "keep me");

        var json = await AssetTools.DownloadToPath(client, AssetId, _root);

        json.Should().Contain("already exists");
        File.ReadAllText(Path.Combine(_root, "clip.mp4")).Should().Be("keep me");
    }

    [Fact]
    public async Task DownloadOriginal_TooLarge_PointsAtLocalPathAndSaveTool()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient(
            downloadMode: "base64", maxInlineDownloadBytes: 10,
            localPathMap: "/data/library=/Users/me/NAS/photos/library", downloadDirs: _root);
        handler.When(HttpMethod.Get, $"*/assets/{AssetId}").Respond("application/json", TestFixtures.ToJson(LibraryAsset()));
        handler.When(HttpMethod.Get, $"*/assets/{AssetId}/original").Respond("video/mp4", new MemoryStream(new byte[100]));

        var result = await AssetTools.DownloadOriginal(client, AssetId);

        var text = result.Content.OfType<TextContentBlock>().Single().Text;
        using var doc = JsonDocument.Parse(text);
        var details = doc.RootElement.GetProperty("error").GetProperty("details");
        details.GetProperty("local_path").GetString().Should().Be("/Users/me/NAS/photos/library/alice/2026/clip.mp4");
        details.GetProperty("hint").GetString().Should().Contain("immich_assets_download_to_path");
    }

    [Fact]
    public async Task AssetsGet_IncludesLocalPath()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient(localPathMap: "/data/library=/Users/me/lib");
        handler.When(HttpMethod.Get, $"*/assets/{AssetId}").Respond("application/json", TestFixtures.ToJson(LibraryAsset()));

        var json = await AssetTools.Get(client, AssetId);

        json.Should().Contain("\"localPath\":\"/Users/me/lib/alice/2026/clip.mp4\"");
    }

    [Fact]
    public async Task DownloadThumbnail_RequestsSmallSize_WhenAsked()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient(downloadMode: "base64");
        handler.When(HttpMethod.Get, $"*/assets/{AssetId}").Respond("application/json", TestFixtures.ToJson(LibraryAsset()));
        handler.When(HttpMethod.Get, $"*/assets/{AssetId}/thumbnail")
            .WithQueryString("size", "thumbnail")
            .Respond("image/webp", new MemoryStream(new byte[] { 1, 2, 3 }));

        var result = await AssetTools.DownloadThumbnail(client, AssetId, size: "thumbnail");

        result.Content.OfType<ImageContentBlock>().Should().ContainSingle().Which.MimeType.Should().Be("image/webp");
    }

    [Fact]
    public async Task MetadataSearch_ResolvesPersonNames_AndReportsCountAndHasMore()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient(localPathMap: "/data/library=/Users/me/lib");
        handler.When(HttpMethod.Get, "*/search/person")
            .WithQueryString("name", "alice")
            .Respond("application/json", TestFixtures.ToJson(new[]
            {
                new { id = "p-2", name = "Alice Smith" },
                new { id = "p-1", name = "Alice" }
            }));

        string? body = null;
        var asset = LibraryAsset() with
        {
            People = [new PersonFace { Id = "p-1", Name = "Alice" }, new PersonFace { Id = "p-9", Name = "" }]
        };
        handler.When(HttpMethod.Post, "*/search/metadata")
            .With(req => { body = req.Content!.ReadAsStringAsync().Result; return true; })
            .Respond("application/json", TestFixtures.ToJson(SearchPayload([asset], "2")));

        var json = await SearchTools.MetadataSearch(client, size: 1, type: "video", personNames: "alice", takenAfter: "2025-01-01");

        body.Should().Contain("\"personIds\":[\"p-1\"]").And.Contain("\"type\":\"VIDEO\"").And.Contain("\"withPeople\":true");
        using var doc = JsonDocument.Parse(json);
        var meta = doc.RootElement.GetProperty("meta");
        meta.GetProperty("count").GetInt32().Should().Be(1);
        meta.GetProperty("has_more").GetBoolean().Should().BeTrue();
        meta.GetProperty("total").ValueKind.Should().Be(JsonValueKind.Null);
        var item = doc.RootElement.GetProperty("result")[0];
        item.GetProperty("people").EnumerateArray().Select(p => p.GetString()).Should().Equal("Alice");
        item.GetProperty("localPath").GetString().Should().Be("/Users/me/lib/alice/2026/clip.mp4");
        item.TryGetProperty("thumbhash", out _).Should().BeFalse();
    }

    [Fact]
    public async Task SmartSearch_ReturnsValidationError_ForUnknownPersonName()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient();
        handler.When(HttpMethod.Get, "*/search/person").Respond("application/json", "[]");

        var json = await SearchTools.SmartSearch(client, "beach", personNames: "Nobody");

        json.Should().Contain("VALIDATION").And.Contain("No person named");
    }

    [Fact]
    public async Task SmartSearch_SendsAlbumAndTagFilters_AndDropsTypeAll()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient();
        string? body = null;
        handler.When(HttpMethod.Post, "*/search/smart")
            .With(req => { body = req.Content!.ReadAsStringAsync().Result; return true; })
            .Respond("application/json", TestFixtures.ToJson(SearchPayload([], null)));

        await SearchTools.SmartSearch(client, "robot", type: "ALL", albumIds: "a1,a2", tagIds: "t1", rating: 4);

        body.Should().Contain("\"albumIds\":[\"a1\",\"a2\"]").And.Contain("\"tagIds\":[\"t1\"]")
            .And.Contain("\"rating\":4").And.NotContain("\"type\"");
    }

    [Fact]
    public async Task PeopleList_SearchesByName()
    {
        var (client, handler) = MockHttpClientFactory.CreateMockClient();
        handler.When(HttpMethod.Get, "*/search/person")
            .WithQueryString("name", "Bob")
            .Respond("application/json", TestFixtures.ToJson(new[] { new { id = "p-3", name = "Bobby" } }));

        var json = await PeopleTools.List(client, name: "Bob");

        json.Should().Contain("\"Bobby\"").And.Contain("\"count\":1");
    }
}
