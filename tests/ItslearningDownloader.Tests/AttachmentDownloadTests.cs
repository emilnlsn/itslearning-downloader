using System.Text;
using ItslearningDownloader.Fetching;
using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Tests;

public sealed class AttachmentDownloadTests : IDisposable
{
    private readonly string _tempVault;

    public AttachmentDownloadTests()
    {
        _tempVault = Path.Combine(Path.GetTempPath(), $"itslearning-attach-test-{Guid.NewGuid():N}");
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
    public async Task DownloadAllAsync_SkipsAlreadyDownloadedFiles_WithoutInvokingDownloader()
    {
        var writer = new ObsidianWriter(_tempVault);
        var existingPath = writer.ResolveAttachmentPath("OSDS", "Lecture 1", "Week 1: Slides.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(existingPath)!);
        var existingBytes = Encoding.UTF8.GetBytes("existing-pdf-bytes");
        await File.WriteAllBytesAsync(existingPath, existingBytes);

        var courses = new[]
        {
            new Course(
                "OSDS",
                [
                    new Lecture(
                        "Lecture 1",
                        new DateOnly(2026, 9, 3),
                        null,
                        [
                            new Attachment("Week 1: Slides.pdf", "https://example.com/slides.pdf"),
                            new Attachment("Exercise: Sheet 1?.pdf", "https://example.com/ex1.pdf")
                        ])
                ])
        };

        var requestedUrls = new List<string>();
        var summary = await AttachmentDownloadOrchestrator.DownloadAllAsync(
            courses,
            writer,
            async (attachment, tempPath, ct) =>
            {
                requestedUrls.Add(attachment.DownloadUrl);
                await File.WriteAllBytesAsync(tempPath, Encoding.UTF8.GetBytes("new-bytes"), ct);
            });

        var skipped = Assert.Single(summary.SkippedFiles);
        Assert.Equal(existingPath, skipped);
        Assert.Equal(existingBytes, await File.ReadAllBytesAsync(existingPath));

        var downloaded = Assert.Single(summary.DownloadedFiles);
        var expectedDownloadedPath = writer.ResolveAttachmentPath("OSDS", "Lecture 1", "Exercise: Sheet 1?.pdf");
        Assert.Equal(expectedDownloadedPath, downloaded);
        Assert.Equal("new-bytes", await File.ReadAllTextAsync(downloaded));

        Assert.Empty(summary.FailedFiles);
        Assert.Equal(["https://example.com/ex1.pdf"], requestedUrls);
    }

    [Fact]
    public async Task DownloadAllAsync_HandlesDownloadFailuresGracefully_CleansTempFile_AndContinues()
    {
        var writer = new ObsidianWriter(_tempVault);
        var courses = new[]
        {
            new Course(
                "OSDS",
                [
                    new Lecture(
                        "Lecture 1",
                        null,
                        null,
                        [
                            new Attachment("broken.pdf", "https://example.com/broken.pdf"),
                            new Attachment("working.pdf", "https://example.com/working.pdf")
                        ])
                ])
        };

        var summary = await AttachmentDownloadOrchestrator.DownloadAllAsync(
            courses,
            writer,
            async (attachment, tempPath, ct) =>
            {
                await File.WriteAllBytesAsync(tempPath, Encoding.UTF8.GetBytes("partial"), ct);
                if (attachment.FileName == "broken.pdf")
                {
                    throw new InvalidOperationException("Simulated network error");
                }
            });

        var failed = Assert.Single(summary.FailedFiles);
        Assert.Equal(writer.ResolveAttachmentPath("OSDS", "Lecture 1", "broken.pdf"), failed);
        Assert.False(File.Exists(failed));

        var detail = Assert.Single(summary.Failures);
        Assert.Equal("OSDS", detail.CourseTitle);
        Assert.Equal("Lecture 1", detail.LectureTitle);
        Assert.Equal("broken.pdf", detail.FileName);
        Assert.Equal("https://example.com/broken.pdf", detail.DownloadUrl);
        Assert.Equal(failed, detail.TargetPath);
        Assert.Equal("Simulated network error", detail.Reason);

        var downloaded = Assert.Single(summary.DownloadedFiles);
        Assert.Equal(writer.ResolveAttachmentPath("OSDS", "Lecture 1", "working.pdf"), downloaded);
        Assert.True(File.Exists(downloaded));

        var leftoverPartFiles = Directory.GetFiles(_tempVault, "*.part", SearchOption.AllDirectories);
        Assert.Empty(leftoverPartFiles);
    }

    [Theory]
    [InlineData("application/pdf", null, "slides.pdf", true)]
    [InlineData("application/zip", "attachment; filename=\"code.zip\"", "code.zip", true)]
    [InlineData("text/html; charset=utf-8", null, "slides.pdf", false)]
    [InlineData("text/html; charset=utf-8", "attachment; filename=\"report.html\"", "report.html", true)]
    [InlineData("text/html; charset=utf-8", null, "index.html", true)]
    public void IsFilePayload_DistinguishesBinaryOrAttachmentPayloadsFromHtmlPages(
        string? contentType,
        string? contentDisposition,
        string fileName,
        bool expected)
    {
        var actual = ItslearningCourseFetcher.IsFilePayload(contentType, contentDisposition, fileName);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task DownloadAllAsync_ReportsProgressForSkippedDownloadedAndFailedAttachments()
    {
        var writer = new ObsidianWriter(_tempVault);
        var existingPath = writer.ResolveAttachmentPath("OSDS", "Lecture 1", "existing.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(existingPath)!);
        await File.WriteAllBytesAsync(existingPath, Encoding.UTF8.GetBytes("existing"));

        var courses = new[]
        {
            new Course(
                "OSDS",
                [
                    new Lecture(
                        "Lecture 1",
                        null,
                        null,
                        [
                            new Attachment("existing.pdf", "https://example.com/existing.pdf"),
                            new Attachment("ok.pdf", "https://example.com/ok.pdf"),
                            new Attachment("fail.pdf", "https://example.com/fail.pdf")
                        ])
                ])
        };

        var reported = new List<SyncProgress>();
        var progress = new RecordingProgress(reported);

        var summary = await AttachmentDownloadOrchestrator.DownloadAllAsync(
            courses,
            writer,
            async (attachment, tempPath, ct) =>
            {
                if (attachment.FileName == "fail.pdf")
                {
                    throw new InvalidOperationException("Boom");
                }

                await File.WriteAllBytesAsync(tempPath, Encoding.UTF8.GetBytes("ok"), ct);
            },
            progress);

        Assert.Single(summary.SkippedFiles);
        Assert.Single(summary.DownloadedFiles);
        Assert.Single(summary.FailedFiles);

        Assert.Contains(reported, p => p.Message.Contains("existing.pdf") && p.Current == 1 && p.Total == 3);
        Assert.Contains(reported, p => p.Message.Contains("Downloaded 'ok.pdf'") && p.Current == 2 && p.Total == 3);
        Assert.Contains(reported, p => p.Level == SyncProgressLevel.Warning && p.Message.Contains("fail.pdf") && p.Current == 3 && p.Total == 3);
    }

    private sealed class RecordingProgress(List<SyncProgress> target) : IProgress<SyncProgress>
    {
        public void Report(SyncProgress value) => target.Add(value);
    }
}
