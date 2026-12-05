using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Tests;

public sealed class ObsidianWriterTests : IDisposable
{
    private readonly string _tempVault;

    public ObsidianWriterTests()
    {
        _tempVault = Path.Combine(Path.GetTempPath(), $"itslearning-writer-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempVault);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempVault))
        {
            Directory.Delete(_tempVault, recursive: true);
        }
    }

    [Fact]
    public void WriteCourses_CreatesExpectedDirectoryLayoutAndFrontmatter()
    {
        var writer = new ObsidianWriter(_tempVault);
        var courses = new[]
        {
            new Course(
                "DM507: \"Algorithms\"",
                [
                    new Lecture("Lecture 1: Asymptotics / O-Notation", new DateOnly(2026, 9, 1)),
                    new Lecture("Lecture 2: Recurrences", null)
                ])
        };

        var summary = writer.WriteCourses(courses);

        Assert.Equal(2, summary.CreatedFiles.Count);
        Assert.Empty(summary.SkippedFiles);

        var firstPath = writer.ResolveNotePath("DM507: \"Algorithms\"", "Lecture 1: Asymptotics / O-Notation");
        Assert.True(File.Exists(firstPath));
        var firstContent = File.ReadAllText(firstPath);
        Assert.Contains("course: \"DM507: \\\"Algorithms\\\"\"", firstContent);
        Assert.Contains("lecture: \"Lecture 1: Asymptotics / O-Notation\"", firstContent);
        Assert.Contains("date: 2026-09-01", firstContent);
        Assert.Contains("# Lecture 1: Asymptotics / O-Notation", firstContent);

        var secondPath = writer.ResolveNotePath("DM507: \"Algorithms\"", "Lecture 2: Recurrences");
        Assert.True(File.Exists(secondPath));
        var secondContent = File.ReadAllText(secondPath);
        Assert.Contains("date: \"\"", secondContent);
    }

    [Fact]
    public void WriteCourses_IsIdempotent_AndNeverOverwritesExistingFiles()
    {
        var writer = new ObsidianWriter(_tempVault);
        var courses = new[]
        {
            new Course(
                "DM552: Programming Languages",
                [
                    new Lecture("Week 1: Syntax", new DateOnly(2026, 9, 2)),
                    new Lecture("Week 2: Types", new DateOnly(2026, 9, 9))
                ])
        };

        var existingPath = writer.ResolveNotePath("DM552: Programming Languages", "Week 1: Syntax");
        Directory.CreateDirectory(Path.GetDirectoryName(existingPath)!);
        const string userContent = "My existing study notes\nDo not touch!\n";
        File.WriteAllText(existingPath, userContent);

        var firstRun = writer.WriteCourses(courses);

        Assert.Single(firstRun.SkippedFiles);
        Assert.Equal(existingPath, firstRun.SkippedFiles[0]);
        Assert.Single(firstRun.CreatedFiles);
        Assert.Equal(userContent, File.ReadAllText(existingPath));

        var secondRun = writer.WriteCourses(courses);

        Assert.Empty(secondRun.CreatedFiles);
        Assert.Equal(2, secondRun.SkippedFiles.Count);
        Assert.Equal(userContent, File.ReadAllText(existingPath));
    }

    [Fact]
    public void WriteCourses_WritesLectureContentBelowHeading_AndRespectsIdempotency()
    {
        var writer = new ObsidianWriter(_tempVault);
        const string body = "Key topics covered.\n\n## Resources\n\n- **File:** [Slides.pdf](https://example.com/slides.pdf)";
        var courses = new[]
        {
            new Course(
                "OSDS",
                [
                    new Lecture("01: Intro - Lecture", new DateOnly(2026, 9, 3), body)
                ])
        };

        var firstRun = writer.WriteCourses(courses);

        var notePath = Assert.Single(firstRun.CreatedFiles);
        var actualContent = File.ReadAllText(notePath);
        const string expectedContent =
            "---\n" +
            "course: \"OSDS\"\n" +
            "lecture: \"01: Intro - Lecture\"\n" +
            "date: 2026-09-03\n" +
            "---\n\n" +
            "# 01: Intro - Lecture\n\n" +
            "Key topics covered.\n\n" +
            "## Resources\n\n" +
            "- **File:** [Slides.pdf](https://example.com/slides.pdf)\n";
        Assert.Equal(expectedContent, actualContent);

        File.AppendAllText(notePath, "\nUser notes.\n");
        var secondRun = writer.WriteCourses(courses);

        Assert.Empty(secondRun.CreatedFiles);
        Assert.Single(secondRun.SkippedFiles);
        Assert.Contains("User notes.", File.ReadAllText(notePath));
    }

    [Fact]
    public void WriteCourses_AppendsResourcesWikiLinksForAttachments_WithAndWithoutContent()
    {
        var writer = new ObsidianWriter(_tempVault);
        var attachments = new[]
        {
            new Attachment("Week 1: Slides / Intro.pdf", "https://example.com/1"),
            new Attachment("notes.docx", "https://example.com/2"),
            new Attachment("Week 1: Slides / Intro.pdf", "https://example.com/dup")
        };

        var courses = new[]
        {
            new Course(
                "OSDS",
                [
                    new Lecture("Lecture 1", new DateOnly(2026, 9, 3), "Summary text.", attachments),
                    new Lecture("Lecture 2", null, null, attachments)
                ])
        };

        var summary = writer.WriteCourses(courses);

        Assert.Equal(2, summary.CreatedFiles.Count);

        var withContent = File.ReadAllText(writer.ResolveNotePath("OSDS", "Lecture 1"));
        const string expectedWithContent =
            "---\n" +
            "course: \"OSDS\"\n" +
            "lecture: \"Lecture 1\"\n" +
            "date: 2026-09-03\n" +
            "---\n\n" +
            "# Lecture 1\n\n" +
            "Summary text.\n\n" +
            "## Resources\n\n" +
            "- [[Week 1 Slides Intro.pdf]]\n" +
            "- [[notes.docx]]\n";
        Assert.Equal(expectedWithContent, withContent);

        var withoutContent = File.ReadAllText(writer.ResolveNotePath("OSDS", "Lecture 2"));
        const string expectedWithoutContent =
            "---\n" +
            "course: \"OSDS\"\n" +
            "lecture: \"Lecture 2\"\n" +
            "date: \"\"\n" +
            "---\n\n" +
            "# Lecture 2\n\n" +
            "## Resources\n\n" +
            "- [[Week 1 Slides Intro.pdf]]\n" +
            "- [[notes.docx]]\n";
        Assert.Equal(expectedWithoutContent, withoutContent);
    }

    [Fact]
    public void WriteCourses_DoesNotOverwriteExistingNote_WhenAttachmentsAreAdded()
    {
        var writer = new ObsidianWriter(_tempVault);
        var notePath = writer.ResolveNotePath("OSDS", "Lecture 1");
        Directory.CreateDirectory(Path.GetDirectoryName(notePath)!);
        const string existingNotes = "Existing user notes must remain intact.\n";
        File.WriteAllText(notePath, existingNotes);

        var courses = new[]
        {
            new Course(
                "OSDS",
                [
                    new Lecture(
                        "Lecture 1",
                        new DateOnly(2026, 9, 3),
                        "New content",
                        [new Attachment("slides.pdf", "https://example.com/slides.pdf")])
                ])
        };

        var summary = writer.WriteCourses(courses);

        Assert.Empty(summary.CreatedFiles);
        Assert.Single(summary.SkippedFiles);
        Assert.Equal(existingNotes, File.ReadAllText(notePath));
    }

    [Fact]
    public void WriteCourses_NormalizesNewlinesInHeading_AndDisambiguatesCollidingMdAttachment()
    {
        var writer = new ObsidianWriter(_tempVault);
        var courses = new[]
        {
            new Course(
                "OSDS",
                [
                    new Lecture(
                        "Lecture 1\r\nPart A",
                        new DateOnly(2026, 9, 3),
                        "Body",
                        [new Attachment("Lecture 1 Part A.md", "https://example.com/note.md")])
                ])
        };

        var summary = writer.WriteCourses(courses);

        var notePath = Assert.Single(summary.CreatedFiles);
        var attachmentPath = writer.ResolveAttachmentPath("OSDS", "Lecture 1\r\nPart A", "Lecture 1 Part A.md");
        Assert.NotEqual(notePath, attachmentPath);
        Assert.EndsWith("Lecture 1 Part A (attachment).md", attachmentPath, StringComparison.Ordinal);

        var content = File.ReadAllText(notePath);
        Assert.Contains("# Lecture 1 Part A\n", content);
        Assert.Contains("- [[Lecture 1 Part A (attachment).md]]", content);
    }

    [Fact]
    public void WriteCourses_OmitsResourcesSection_WhenIncludeAttachmentLinksIsFalse()
    {
        var writer = new ObsidianWriter(_tempVault);
        var courses = new[]
        {
            new Course(
                "OSDS",
                [
                    new Lecture(
                        "Lecture 1",
                        new DateOnly(2026, 9, 3),
                        "Summary.",
                        [new Attachment("slides.pdf", "https://example.com/slides.pdf")])
                ])
        };

        var summary = writer.WriteCourses(courses, includeAttachmentLinks: false);

        var notePath = Assert.Single(summary.CreatedFiles);
        var content = File.ReadAllText(notePath);
        Assert.DoesNotContain("## Resources", content);
        Assert.DoesNotContain("[[slides.pdf]]", content);
    }

    [Fact]
    public void ResolveNotePath_SupportsRootVaultPath()
    {
        var rootVault = Path.GetPathRoot(Path.GetTempPath())!;
        var writer = new ObsidianWriter(rootVault);

        var notePath = writer.ResolveNotePath("OSDS", "Lecture 1");

        Assert.StartsWith(rootVault, notePath, StringComparison.Ordinal);
        Assert.EndsWith(Path.Combine("OSDS", "Lecture 1", "Lecture 1.md"), notePath, StringComparison.Ordinal);
    }
}
