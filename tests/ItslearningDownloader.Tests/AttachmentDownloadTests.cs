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
    [InlineData(null, "attachment; filename*=UTF-8''Dataset_Diabetes.xlsx", "Dataset_Diabetes.xlsx", true)]
    [InlineData("", "attachment; filename*=UTF-8''Dataset_Diabetes.xlsx", "Dataset_Diabetes.xlsx", true)]
    [InlineData("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", null, "Dataset_Diabetes.xlsx", true)]
    [InlineData("text/html; charset=utf-8", null, "Dataset_Diabetes.xlsx", false)]
    [InlineData("application/xhtml+xml; charset=utf-8", null, "slides.pdf", false)]
    [InlineData("application/json; charset=utf-8", null, "slides.pdf", false)]
    [InlineData("application/json; charset=utf-8", null, "data.json", true)]
    public void IsFilePayload_DistinguishesBinaryOrAttachmentPayloadsFromHtmlPages(
        string? contentType,
        string? contentDisposition,
        string fileName,
        bool expected)
    {
        var actual = ItslearningCourseFetcher.IsFilePayload(contentType, contentDisposition, fileName);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(
        "https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?ui=en-US&rs=da-DK&WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F12345",
        "tok123",
        "https://eu1wopi.itslearning.com/wopi/files/12345/contents?access_token=tok123")]
    [InlineData(
        "https://word-view.officeapps.live.com/wv/wordviewerframe.aspx?wopisrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2Fabc%2F&embed=1",
        "tok_abc-123",
        "https://eu1wopi.itslearning.com/wopi/files/abc/contents?access_token=tok_abc-123")]
    [InlineData(
        "https://powerpoint.officeapps.live.com/p/PowerPointFrame.aspx?WopiSrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F99%3Fver%3D2",
        "abc+def/ghi=",
        "https://eu1wopi.itslearning.com/wopi/files/99/contents?ver=2&access_token=abc%2Bdef%2Fghi%3D")]
    [InlineData(
        "https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2Ffile%2Bname%2Fcontents%2F%3Ffoo%3Dbar",
        "  tok  ",
        "https://eu1wopi.itslearning.com/wopi/files/file+name/contents?foo=bar&access_token=tok")]
    public void TryBuildWopiContentsUrl_BuildsTokenizedContentsUrl_ForValidOfficeOnlineActions(
        string formActionUrl,
        string accessToken,
        string expected)
    {
        var actual = ItslearningCourseFetcher.TryBuildWopiContentsUrl(formActionUrl, accessToken);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null, "tok")]
    [InlineData("", "tok")]
    [InlineData("   ", "tok")]
    [InlineData("not-a-url", "tok")]
    [InlineData("/relative/path?WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F1", "tok")]
    [InlineData("ftp://excel.officeapps.live.com/view?WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F1", "tok")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?ui=en-US", "tok")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=", "tok")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=javascript%3Aalert(1)", "tok")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=%ZZ", "tok")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F1", null)]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F1", "")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F1", "   ")]
    public void TryBuildWopiContentsUrl_ReturnsNull_ForInvalidInputs(
        string? formActionUrl,
        string? accessToken)
    {
        var actual = ItslearningCourseFetcher.TryBuildWopiContentsUrl(formActionUrl, accessToken);

        Assert.Null(actual);
    }

    [Theory]
    [InlineData(
        "https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F12345",
        "tok+1/2=",
        "https://eu1wopi.itslearning.com/wopi/files/12345?access_token=tok%2B1%2F2%3D")]
    [InlineData(
        "https://word-view.officeapps.live.com/wv/wordviewerframe.aspx?wopisrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F99%3Fver%3D2",
        "tok_99-a",
        "https://eu1wopi.itslearning.com/wopi/files/99?ver=2&access_token=tok_99-a")]
    public void TryBuildWopiCheckFileInfoUrl_BuildsTokenizedCheckFileInfoUrl(
        string formActionUrl,
        string accessToken,
        string expected)
    {
        var actual = ItslearningCourseFetcher.TryBuildWopiCheckFileInfoUrl(formActionUrl, accessToken);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null, "tok")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx", "tok")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=ftp%3A%2F%2Fexample.com%2Ffile", "tok")]
    [InlineData("https://excel.officeapps.live.com/x/_layouts/xlviewerinternal.aspx?WOPISrc=https%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F1", "")]
    public void TryBuildWopiCheckFileInfoUrl_ReturnsNull_ForInvalidInputs(
        string? formActionUrl,
        string? accessToken)
    {
        var actual = ItslearningCourseFetcher.TryBuildWopiCheckFileInfoUrl(formActionUrl, accessToken);

        Assert.Null(actual);
    }

    [Theory]
    [InlineData(
        """{"BaseFileName":"Dataset_Diabetes.xlsx","DownloadUrl":"https://eu1wopi.itslearning.com/download/123?sig=a%2Bb"}""",
        "https://eu1wopi.itslearning.com/download/123?sig=a%2Bb")]
    [InlineData(
        """{"downloadUrl":"  https://eu1wopi.itslearning.com/download/456  "}""",
        "https://eu1wopi.itslearning.com/download/456")]
    [InlineData(
        """{"DOWNLOADURL":"http://localhost:8080/files/data.xlsx"}""",
        "http://localhost:8080/files/data.xlsx")]
    public void TryExtractWopiDownloadUrl_ExtractsValidHttpDownloadUrl_CaseInsensitively(
        string checkFileInfoJson,
        string expected)
    {
        var actual = ItslearningCourseFetcher.TryExtractWopiDownloadUrl(checkFileInfoJson);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not-json")]
    [InlineData("[]")]
    [InlineData("\"https://example.com/file.xlsx\"")]
    [InlineData("""{"BaseFileName":"Dataset_Diabetes.xlsx"}""")]
    [InlineData("""{"DownloadUrl":null}""")]
    [InlineData("""{"DownloadUrl":123}""")]
    [InlineData("""{"DownloadUrl":""}""")]
    [InlineData("""{"DownloadUrl":"/relative/download"}""")]
    [InlineData("""{"DownloadUrl":"javascript:alert(1)"}""")]
    public void TryExtractWopiDownloadUrl_ReturnsNull_ForMissingInvalidOrMalformedJson(string? checkFileInfoJson)
    {
        var actual = ItslearningCourseFetcher.TryExtractWopiDownloadUrl(checkFileInfoJson);

        Assert.Null(actual);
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

    [Theory]
    [InlineData("attachment; filename=\"slides.pdf\"", "slides.pdf")]
    [InlineData("attachment; filename*=UTF-8''Dataset%20Diabetes.xlsx", "Dataset Diabetes.xlsx")]
    [InlineData("attachment; filename=notes.txt; filename*=UTF-8''Preferred%20Name.pdf", "Preferred Name.pdf")]
    [InlineData("inline", null)]
    [InlineData(null, null)]
    public void TryExtractFileNameFromContentDisposition_ParsesFilenameHeaders(
        string? header,
        string? expected)
    {
        var actual = AttachmentDownloadOrchestrator.TryExtractFileNameFromContentDisposition(header);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("Lecture 1 Slides", "slides.pdf", "Lecture 1 Slides.pdf")]
    [InlineData("Lecture 1 Slides.pptx", "slides.pdf", "Lecture 1 Slides.pptx")]
    [InlineData("Lecture 1 Slides", null, "Lecture 1 Slides")]
    public void MergeMissingExtension_RestoresExtensionOnlyWhenPlannedNameLacksOne(
        string planned,
        string? server,
        string expected)
    {
        var actual = AttachmentDownloadOrchestrator.MergeMissingExtension(planned, server);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("https://sdu.itslearning.com/LearningToolElement/ViewLearningToolElement.aspx?LearningToolElementId=1", true)]
    [InlineData("https://sdu.itslearning.com/plans/courses/50352/plan/409125/element/2444874", true)]
    [InlineData("https://resource.itslearning.com/File/DownloadRedirect.ashx?id=1", false)]
    public void IsViewerWrapperUrl_DetectsViewerPages(string url, bool expected)
    {
        Assert.Equal(expected, ItslearningCourseFetcher.IsViewerWrapperUrl(url));
    }

    [Fact]
    public void WopiHelpers_RejectPlainHttpForNonLoopbackHosts()
    {
        var nonLoopbackAction = "https://excel.officeapps.live.com/view?WOPISrc=http%3A%2F%2Feu1wopi.itslearning.com%2Fwopi%2Ffiles%2F1";
        Assert.Null(ItslearningCourseFetcher.TryBuildWopiContentsUrl(nonLoopbackAction, "tok"));
        Assert.Null(ItslearningCourseFetcher.TryExtractWopiDownloadUrl("""{"DownloadUrl":"http://eu1wopi.itslearning.com/file"}"""));
    }

    [Fact]
    public async Task DownloadAllAsync_RestoresExtensionFromSuggestedName_AndHandlesConcurrentMoveRaceAsSkipped()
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
                            new Attachment("Renamed Slides", "https://example.com/1"),
                            new Attachment("raced.pdf", "https://example.com/2")
                        ])
                ])
        };

        string? resolvedName = null;
        var summary = await AttachmentDownloadOrchestrator.DownloadAllAsync(
            courses,
            writer,
            async (attachment, tempPath, ct) =>
            {
                await File.WriteAllBytesAsync(tempPath, Encoding.UTF8.GetBytes("payload"), ct);
                if (attachment.FileName == "Renamed Slides")
                {
                    return "original_slides.pdf";
                }

                // Simulate another process creating the target file before File.Move runs.
                var racedTarget = writer.ResolveAttachmentPath("OSDS", "Lecture 1", "raced.pdf");
                await File.WriteAllBytesAsync(racedTarget, Encoding.UTF8.GetBytes("winner"), ct);
                return null;
            },
            progress: null,
            cancellationToken: CancellationToken.None,
            onFileNameResolved: (_, _, _, newName) => resolvedName = newName);

        Assert.Equal("Renamed Slides.pdf", resolvedName);
        var downloaded = Assert.Single(summary.DownloadedFiles);
        Assert.EndsWith("Renamed Slides.pdf", downloaded, StringComparison.Ordinal);

        var skipped = Assert.Single(summary.SkippedFiles);
        Assert.EndsWith("raced.pdf", skipped, StringComparison.Ordinal);
        Assert.Empty(summary.FailedFiles);
    }

    private sealed class RecordingProgress(List<SyncProgress> target) : IProgress<SyncProgress>
    {
        public void Report(SyncProgress value) => target.Add(value);
    }
}
