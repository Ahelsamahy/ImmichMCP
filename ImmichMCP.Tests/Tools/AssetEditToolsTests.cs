using System.Net;
using System.Text.Json;
using FluentAssertions;
using RichardSzalay.MockHttp;
using ImmichMCP.Client;
using ImmichMCP.Models.Assets;
using ImmichMCP.Tests.Fixtures;
using ImmichMCP.Tools;

namespace ImmichMCP.Tests.Tools;

/// <summary>
/// Covers rotating photos through Immich's non-destructive edits API, and undoing it.
/// Saving edits replaces the whole list, so most cases check that other edits survive.
/// </summary>
public class AssetEditToolsTests
{
    private const string Crop = """{"id":"e1","action":"crop","parameters":{"x":1,"y":2,"width":30,"height":40}}""";
    private const string MirrorHorizontal = """{"id":"e2","action":"mirror","parameters":{"axis":"horizontal"}}""";
    private const string MirrorVertical = """{"id":"e3","action":"mirror","parameters":{"axis":"vertical"}}""";

    private static string Rotated(int angle) => $$$"""{"id":"e4","action":"rotate","parameters":{"angle":{{{angle}}}}}""";

    /// <summary>Fake Immich that serves assets and records every change sent to their edits.</summary>
    private sealed class FakeImmich
    {
        public ImmichClient Client { get; }
        public MockHttpMessageHandler Handler { get; }
        public List<(string Method, string Path, string Body)> Changes { get; } = new();

        public FakeImmich() => (Client, Handler) = MockHttpClientFactory.CreateMockClient();

        public FakeImmich With(Asset asset, params string[] edits)
        {
            var url = $"https://photos.example.com/api/assets/{asset.Id}";
            Handler.When(HttpMethod.Get, url).Respond("application/json", TestFixtures.ToJson(asset));
            Handler.When(HttpMethod.Get, $"{url}/edits").Respond("application/json", EditsJson(asset.Id, edits));
            Handler.When(HttpMethod.Put, $"{url}/edits").Respond(req => Record(req, HttpStatusCode.OK, EditsJson(asset.Id)));
            Handler.When(HttpMethod.Delete, $"{url}/edits").Respond(req => Record(req, HttpStatusCode.NoContent, ""));
            return this;
        }

        private HttpResponseMessage Record(HttpRequestMessage req, HttpStatusCode status, string body)
        {
            Changes.Add((req.Method.Method, req.RequestUri!.AbsolutePath, req.Content?.ReadAsStringAsync().Result ?? ""));
            return new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        }

        private static string EditsJson(string id, params string[] edits) =>
            $$"""{"assetId":"{{id}}","edits":[{{string.Join(",", edits)}}]}""";
    }

    private static FakeImmich WithPhoto(params string[] edits) =>
        new FakeImmich().With(TestFixtures.CreateAsset(id: "a1", originalFileName: "photo.jpg"), edits);

    private static JsonElement Result(string response)
    {
        var root = JsonDocument.Parse(response).RootElement;
        root.TryGetProperty("ok", out var ok).Should().BeTrue();
        ok.GetBoolean().Should().BeTrue(response);
        return root.GetProperty("result");
    }

    private static string ErrorCode(string response)
    {
        var root = JsonDocument.Parse(response).RootElement;
        root.TryGetProperty("error", out var error).Should().BeTrue();
        return error.GetProperty("code").GetString()!;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(-90)]
    [InlineData(360)]
    public async Task Rotate_ReturnsValidationError_WhenAngleIsNotAQuarterTurn(int angle)
    {
        var immich = WithPhoto();

        var response = await AssetEditTools.Rotate(immich.Client, "a1", angle, confirm: true);

        ErrorCode(response).Should().Be("VALIDATION");
        immich.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task Rotate_ReturnsValidationError_WhenAssetIdsEmpty()
    {
        var response = await AssetEditTools.Rotate(WithPhoto().Client, " ", 90, confirm: true);

        ErrorCode(response).Should().Be("VALIDATION");
    }

    [Fact]
    public async Task Rotate_OnlyPreviews_WhenNotConfirmed()
    {
        var immich = WithPhoto(Rotated(90));

        var result = Result(await AssetEditTools.Rotate(immich.Client, "a1", 90));

        immich.Changes.Should().BeEmpty();
        result.GetProperty("executed").GetBoolean().Should().BeFalse();
        var item = result.GetProperty("assets")[0];
        item.GetProperty("original_file_name").GetString().Should().Be("photo.jpg");
        item.GetProperty("rotation_before").GetInt32().Should().Be(90);
        item.GetProperty("rotation_after").GetInt32().Should().Be(180);
    }

    [Fact]
    public async Task Rotate_SendsTheRotation_WhenConfirmed()
    {
        var immich = WithPhoto();

        var result = Result(await AssetEditTools.Rotate(immich.Client, "a1", 270, confirm: true));

        result.GetProperty("executed").GetBoolean().Should().BeTrue();
        immich.Changes.Should().Equal(
            ("PUT", "/api/assets/a1/edits", """{"edits":[{"action":"rotate","parameters":{"angle":270}}]}"""));
    }

    [Fact]
    public async Task Rotate_KeepsCropFirstAndMirror_WhenPhotoAlreadyHasEdits()
    {
        var immich = WithPhoto(Crop, MirrorHorizontal);

        await AssetEditTools.Rotate(immich.Client, "a1", 90, confirm: true);

        immich.Changes.Should().ContainSingle().Which.Body.Should().Be(
            """{"edits":[{"action":"crop","parameters":{"x":1,"y":2,"width":30,"height":40}},{"action":"mirror","parameters":{"axis":"horizontal"}},{"action":"rotate","parameters":{"angle":90}}]}""");
    }

    [Fact]
    public async Task Rotate_AddsToAnExistingRotation()
    {
        var immich = WithPhoto(Rotated(270));

        await AssetEditTools.Rotate(immich.Client, "a1", 180, confirm: true);

        immich.Changes.Should().ContainSingle().Which.Body.Should().Be(
            """{"edits":[{"action":"rotate","parameters":{"angle":90}}]}""");
    }

    [Fact]
    public async Task Rotate_SubtractsFromAnExistingRotation_WhenOneMirrorIsAppliedAfterIt()
    {
        var immich = WithPhoto(Rotated(180), MirrorHorizontal);

        await AssetEditTools.Rotate(immich.Client, "a1", 90, confirm: true);

        immich.Changes.Should().ContainSingle().Which.Body.Should().Be(
            """{"edits":[{"action":"rotate","parameters":{"angle":90}},{"action":"mirror","parameters":{"axis":"horizontal"}}]}""");
    }

    [Fact]
    public async Task Rotate_AddsToAnExistingRotation_WhenTwoMirrorsAreAppliedAfterIt()
    {
        var immich = WithPhoto(Rotated(180), MirrorHorizontal, MirrorVertical);

        var result = Result(await AssetEditTools.Rotate(immich.Client, "a1", 90, confirm: true));

        result.GetProperty("assets")[0].GetProperty("rotation_after").GetInt32().Should().Be(270);
        immich.Changes.Should().ContainSingle().Which.Body.Should().Contain("\"angle\":270");
    }

    [Fact]
    public async Task Rotate_RemovesTheEdits_WhenTheTurnBringsThePhotoBackToTheOriginal()
    {
        var immich = WithPhoto(Rotated(270));

        await AssetEditTools.Rotate(immich.Client, "a1", 90, confirm: true);

        immich.Changes.Should().Equal(("DELETE", "/api/assets/a1/edits", ""));
    }

    [Fact]
    public async Task Rotate_TurnsAPhotoOnce_WhenItsIdIsListedTwice()
    {
        var immich = WithPhoto();

        await AssetEditTools.Rotate(immich.Client, "a1,a1", 90, confirm: true);

        immich.Changes.Should().ContainSingle();
    }

    public static TheoryData<string, Asset> UnsupportedAssets()
    {
        var photo = TestFixtures.CreateAsset(id: "bad");
        return new TheoryData<string, Asset>
        {
            { "video", photo with { Type = "VIDEO", OriginalPath = "/u/clip.mp4" } },
            { "live photo", photo with { LivePhotoVideoId = "v1" } },
            { "GIF", photo with { OriginalPath = "/u/ANIM.GIF" } },
            { "SVG", photo with { OriginalPath = "/u/logo.svg" } },
            { "panorama", photo with { ExifInfo = new ExifInfo { ProjectionType = "EQUIRECTANGULAR" } } },
            { "panorama", photo with { OriginalFileName = "pano.insp" } },
        };
    }

    [Theory]
    [MemberData(nameof(UnsupportedAssets))]
    public async Task Rotate_SkipsWithAReasonAndStillRotatesTheRest_WhenImmichCannotEditTheType(string expectedReason, Asset unsupported)
    {
        var immich = WithPhoto().With(unsupported);

        var result = Result(await AssetEditTools.Rotate(immich.Client, "bad,a1", 90, confirm: true));

        var skipped = result.GetProperty("skipped");
        skipped.GetArrayLength().Should().Be(1);
        skipped[0].GetProperty("id").GetString().Should().Be("bad");
        skipped[0].GetProperty("reason").GetString().Should().Contain(expectedReason);
        immich.Changes.Should().ContainSingle().Which.Path.Should().Be("/api/assets/a1/edits");
    }

    [Fact]
    public async Task Rotate_ReportsTheFailureAndContinues_WhenOneAssetIsRejected()
    {
        var immich = new FakeImmich();
        immich.Handler.When(HttpMethod.Get, "https://photos.example.com/api/assets/gone")
            .Respond(HttpStatusCode.BadRequest, "application/json", """{"message":"Not found or no asset.read access"}""");
        immich.With(TestFixtures.CreateAsset(id: "a1"));

        var result = Result(await AssetEditTools.Rotate(immich.Client, "gone,a1", 90, confirm: true));

        result.GetProperty("failed")[0].GetProperty("id").GetString().Should().Be("gone");
        result.GetProperty("failed")[0].GetProperty("reason").GetString().Should().Contain("no asset.read access");
        result.GetProperty("assets").GetArrayLength().Should().Be(1);
        immich.Changes.Should().ContainSingle();
    }

    [Fact]
    public async Task Rotate_ReturnsAnError_WhenEveryAssetFails()
    {
        var immich = new FakeImmich();
        var url = "https://photos.example.com/api/assets/a1";
        immich.Handler.When(HttpMethod.Get, url).Respond("application/json", TestFixtures.ToJson(TestFixtures.CreateAsset(id: "a1")));
        immich.Handler.When(HttpMethod.Get, $"{url}/edits").Respond("application/json", """{"assetId":"a1","edits":[]}""");
        immich.Handler.When(HttpMethod.Put, $"{url}/edits")
            .Respond(HttpStatusCode.Forbidden, "application/json", """{"message":"Missing required permission: asset.edit.create"}""");

        var response = await AssetEditTools.Rotate(immich.Client, "a1", 90, confirm: true);

        ErrorCode(response).Should().Be("UPSTREAM_ERROR");
        response.Should().Contain("asset.edit.create");
    }

    [Fact]
    public async Task UndoRotation_OnlyPreviews_WhenNotConfirmed()
    {
        var immich = WithPhoto(Rotated(90));

        var result = Result(await AssetEditTools.UndoRotation(immich.Client, "a1"));

        immich.Changes.Should().BeEmpty();
        result.GetProperty("executed").GetBoolean().Should().BeFalse();
        result.GetProperty("assets")[0].GetProperty("rotation_after").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task UndoRotation_RemovesTheEdits_WhenRotationIsTheOnlyEdit()
    {
        var immich = WithPhoto(Rotated(90));

        await AssetEditTools.UndoRotation(immich.Client, "a1", confirm: true);

        immich.Changes.Should().Equal(("DELETE", "/api/assets/a1/edits", ""));
    }

    [Fact]
    public async Task UndoRotation_KeepsTheOtherEdits()
    {
        var immich = WithPhoto(Crop, Rotated(90));

        await AssetEditTools.UndoRotation(immich.Client, "a1", confirm: true);

        immich.Changes.Should().Equal(("PUT", "/api/assets/a1/edits",
            """{"edits":[{"action":"crop","parameters":{"x":1,"y":2,"width":30,"height":40}}]}"""));
    }

    [Fact]
    public async Task UndoRotation_Skips_WhenThePhotoIsNotRotated()
    {
        var immich = WithPhoto(Crop);

        var result = Result(await AssetEditTools.UndoRotation(immich.Client, "a1", confirm: true));

        result.GetProperty("skipped")[0].GetProperty("reason").GetString().Should().Contain("not rotated");
        immich.Changes.Should().BeEmpty();
    }
}
