using FluentAssertions;
using ImmichMCP.Utils;

namespace ImmichMCP.Tests.Utils;

public class LocalPathsTests
{
    [Fact]
    public void MapToLocal_UsesLongestMatchingPrefix()
    {
        var map = LocalPaths.ParsePathMap("/data=/mnt/data;/data/library=/Volumes/photos/library");

        LocalPaths.MapToLocal("/data/library/alice/2026/a.mp4", map)
            .Should().Be("/Volumes/photos/library/alice/2026/a.mp4");
        LocalPaths.MapToLocal("/data/upload/b.jpg", map).Should().Be("/mnt/data/upload/b.jpg");
    }

    [Fact]
    public void MapToLocal_MatchesWholeSegmentsOnly()
    {
        var map = LocalPaths.ParsePathMap("/data/library=/Volumes/lib");

        LocalPaths.MapToLocal("/data/library2/x.jpg", map).Should().BeNull();
        LocalPaths.MapToLocal("/data/library", map).Should().BeNull();
    }

    [Fact]
    public void MapToLocal_ReturnsNull_WithoutMap()
    {
        LocalPaths.MapToLocal("/data/library/x.jpg", []).Should().BeNull();
    }

    [Fact]
    public void ParsePathMap_IgnoresMalformedEntries()
    {
        LocalPaths.ParsePathMap("nonsense; =/x ;/a=").Should().BeEmpty();
        LocalPaths.ParsePathMap(null).Should().BeEmpty();
    }

    [Fact]
    public void ResolveAllowedDirectory_AcceptsRootAndChildren()
    {
        var roots = LocalPaths.ParseDirList("/srv/downloads;relative/ignored");

        roots.Should().Equal("/srv/downloads");
        LocalPaths.ResolveAllowedDirectory("/srv/downloads", roots).Should().Be("/srv/downloads");
        LocalPaths.ResolveAllowedDirectory("/srv/downloads/a/b/", roots).Should().Be("/srv/downloads/a/b");
    }

    [Theory]
    [InlineData("/srv/downloads/../etc")]
    [InlineData("/srv/downloads-evil")]
    [InlineData("/etc")]
    [InlineData("downloads")]
    [InlineData("")]
    public void ResolveAllowedDirectory_RejectsPathsOutsideRoots(string dir)
    {
        var roots = LocalPaths.ParseDirList("/srv/downloads");

        LocalPaths.ResolveAllowedDirectory(dir, roots).Should().BeNull();
    }

    [Theory]
    [InlineData("clip.mp4", "clip.mp4")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("a\\b\\c.jpg", "c.jpg")]
    [InlineData("..", null)]
    [InlineData("", null)]
    public void SafeFileName_StripsDirectories(string input, string? expected)
    {
        LocalPaths.SafeFileName(input).Should().Be(expected);
    }
}
