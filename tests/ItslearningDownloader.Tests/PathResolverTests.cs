using ItslearningDownloader.Configuration;
using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Tests;

public sealed class PathResolverTests
{
    [Fact]
    public void ExpandPath_ExpandsTildeUsingUserProfileOverride()
    {
        var fakeHome = Path.Combine(Path.GetTempPath(), "fake-home");

        Assert.Equal(Path.GetFullPath(fakeHome), AppConfig.ExpandPath("~", fakeHome));
        Assert.Equal(
            Path.GetFullPath(Path.Combine(fakeHome, "Obsidian", "Courses")),
            AppConfig.ExpandPath("~/Obsidian/Courses", fakeHome));
        Assert.Equal(
            Path.GetFullPath(Path.Combine(fakeHome, "Obsidian", "Courses")),
            AppConfig.ExpandPath("~\\Obsidian\\Courses", fakeHome));
    }

    [Fact]
    public void ExpandPath_PreservesAbsolutePath()
    {
        var absolute = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "obsidian-vault"));

        Assert.Equal(absolute, AppConfig.ExpandPath(absolute));
    }

    [Fact]
    public void ResolveNotePath_ProducesCourseLectureNoteStructure()
    {
        var vaultRoot = Path.Combine(Path.GetTempPath(), "vault-resolver-test");
        var writer = new ObsidianWriter(vaultRoot);

        var notePath = writer.ResolveNotePath("DM507: Algorithms", "Lecture 01: Intro / Basics...");

        var expected = Path.GetFullPath(Path.Combine(
            vaultRoot,
            "DM507 Algorithms",
            "Lecture 01 Intro Basics",
            "Lecture 01 Intro Basics.md"));
        Assert.Equal(expected, notePath);
    }

    [Fact]
    public void ResolveAttachmentPath_ProducesSanitizedPathInLectureDirectory()
    {
        var vaultRoot = Path.Combine(Path.GetTempPath(), "vault-resolver-test");
        var writer = new ObsidianWriter(vaultRoot);

        var attachmentPath = writer.ResolveAttachmentPath(
            "DM507: Algorithms",
            "Lecture 01: Intro / Basics...",
            "Week 1: Slides / Notes... .pdf");

        var expected = Path.GetFullPath(Path.Combine(
            vaultRoot,
            "DM507 Algorithms",
            "Lecture 01 Intro Basics",
            "Week 1 Slides Notes.pdf"));
        Assert.Equal(expected, attachmentPath);
    }
}
