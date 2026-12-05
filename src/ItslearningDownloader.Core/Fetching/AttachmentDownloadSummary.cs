namespace ItslearningDownloader.Fetching;

/// <summary>
/// Details about an attachment that failed to download.
/// </summary>
public sealed record FailedAttachment(
    string CourseTitle,
    string LectureTitle,
    string FileName,
    string DownloadUrl,
    string TargetPath,
    string Reason);

/// <summary>
/// Summary of attachment download results for a sync run.
/// </summary>
public sealed record AttachmentDownloadSummary(
    IReadOnlyList<string> DownloadedFiles,
    IReadOnlyList<string> SkippedFiles,
    IReadOnlyList<string> FailedFiles,
    IReadOnlyList<FailedAttachment>? FailureDetails = null)
{
    /// <summary>
    /// Gets the structured details for failed attachment downloads, or an empty list if none were recorded.
    /// </summary>
    public IReadOnlyList<FailedAttachment> Failures => FailureDetails ?? [];
}
