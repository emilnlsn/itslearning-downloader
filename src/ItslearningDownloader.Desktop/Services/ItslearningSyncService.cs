using ItslearningDownloader.Auth;
using ItslearningDownloader.Fetching;
using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Executes Playwright authentication, itslearning API fetching, and Obsidian writing off the UI thread.
/// </summary>
public sealed class ItslearningSyncService : ISyncService
{
    /// <inheritdoc />
    public Task<string> SignInAsync(
        string itslearningUrl,
        string authFilePath,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            var authService = new AuthService(itslearningUrl, authFilePath);
            return await authService.LoginAsync(progress, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CourseSummary>> FetchCourseListAsync(
        string itslearningUrl,
        string authFilePath,
        bool includeUnstarred,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            var authService = new AuthService(itslearningUrl, authFilePath);
            var fetcher = new ItslearningCourseFetcher(authService, includeUnstarred, progress: progress);
            return await fetcher.FetchCourseListAsync(includeUnstarred, progress, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<SyncResult> SyncCoursesAsync(
        string itslearningUrl,
        string authFilePath,
        string vaultPath,
        IReadOnlyList<int> selectedCourseIds,
        bool downloadAttachments,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            var writer = new ObsidianWriter(vaultPath);
            var authService = new AuthService(itslearningUrl, authFilePath);
            var fetcher = new ItslearningCourseFetcher(authService, progress: progress);

            var courses = await fetcher.SyncCoursesAsync(
                selectedCourseIds,
                downloadAttachments ? writer.VaultPath : null,
                progress,
                cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new SyncProgress("Writing Markdown notes to Obsidian vault...", Stage: "Writing"));
            var writeSummary = writer.WriteCourses(courses);

            return new SyncResult(courses, writeSummary, fetcher.LastDownloadSummary);
        }, cancellationToken);
    }
}
