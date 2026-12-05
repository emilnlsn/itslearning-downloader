using ItslearningDownloader.Fetching;
using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Result of syncing selected courses and writing notes/attachments to the Obsidian vault.
/// </summary>
public sealed record SyncResult(
    IReadOnlyList<Course> Courses,
    WriteSummary WriteSummary,
    AttachmentDownloadSummary? DownloadSummary);

/// <summary>
/// Performs interactive SSO sign-in, course discovery, and Obsidian vault synchronization.
/// </summary>
public interface ISyncService
{
    /// <summary>
    /// Launches interactive SSO sign-in and returns the saved session file path.
    /// </summary>
    Task<string> SignInAsync(
        string itslearningUrl,
        string authFilePath,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches available course summaries from itslearning.
    /// </summary>
    Task<IReadOnlyList<CourseSummary>> FetchCourseListAsync(
        string itslearningUrl,
        string authFilePath,
        bool includeUnstarred,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Syncs the selected courses, writes Markdown notes, and optionally downloads attachments.
    /// </summary>
    Task<SyncResult> SyncCoursesAsync(
        string itslearningUrl,
        string authFilePath,
        string vaultPath,
        IReadOnlyList<int> selectedCourseIds,
        bool downloadAttachments,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
