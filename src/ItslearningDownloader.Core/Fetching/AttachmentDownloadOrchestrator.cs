using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Fetching;

/// <summary>
/// Coordinates idempotent, atomic attachment downloads into each lecture's folder.
/// </summary>
public static class AttachmentDownloadOrchestrator
{
    /// <summary>
    /// Downloads missing attachments for the given courses into their lecture folders, skipping files that already exist.
    /// </summary>
    public static Task<AttachmentDownloadSummary> DownloadAllAsync(
        IEnumerable<Course> courses,
        ObsidianWriter writer,
        Func<Attachment, string, CancellationToken, Task> downloadToTempFileAsync,
        CancellationToken cancellationToken)
    {
        return DownloadAllAsync(courses, writer, downloadToTempFileAsync, progress: null, cancellationToken);
    }

    /// <summary>
    /// Downloads missing attachments for the given courses into their lecture folders, skipping files that already exist.
    /// </summary>
    public static async Task<AttachmentDownloadSummary> DownloadAllAsync(
        IEnumerable<Course> courses,
        ObsidianWriter writer,
        Func<Attachment, string, CancellationToken, Task> downloadToTempFileAsync,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(courses);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(downloadToTempFileAsync);

        var courseList = courses as IReadOnlyList<Course> ?? courses.ToList();
        var totalAttachments = courseList
            .SelectMany(c => c.Lectures)
            .Sum(l => l.Attachments?.Count ?? 0);

        var downloaded = new List<string>();
        var skipped = new List<string>();
        var failed = new List<string>();
        var failureDetails = new List<FailedAttachment>();
        var processed = 0;

        foreach (var course in courseList)
        {
            foreach (var lecture in course.Lectures)
            {
                if (lecture.Attachments is null || lecture.Attachments.Count == 0)
                {
                    continue;
                }

                foreach (var attachment in lecture.Attachments)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var targetPath = writer.ResolveAttachmentPath(course.Title, lecture.Title, attachment.FileName);
                    if (File.Exists(targetPath))
                    {
                        skipped.Add(targetPath);
                        processed++;
                        progress?.Report(new SyncProgress(
                            $"Skipped existing attachment '{attachment.FileName}'",
                            processed,
                            totalAttachments,
                            SyncProgressLevel.Info,
                            "Attachments"));
                        continue;
                    }

                    var directory = Path.GetDirectoryName(targetPath)!;
                    Directory.CreateDirectory(directory);

                    var tempPath = $"{targetPath}.{Guid.NewGuid():N}.part";
                    try
                    {
                        progress?.Report(new SyncProgress(
                            $"Downloading '{attachment.FileName}' ({course.Title})...",
                            processed,
                            totalAttachments,
                            SyncProgressLevel.Info,
                            "Attachments"));

                        await downloadToTempFileAsync(attachment, tempPath, cancellationToken);

                        if (!File.Exists(tempPath))
                        {
                            throw new IOException("Downloader did not produce a file.");
                        }

                        if (File.Exists(targetPath))
                        {
                            DeleteIfExists(tempPath);
                            skipped.Add(targetPath);
                            processed++;
                            progress?.Report(new SyncProgress(
                                $"Skipped existing attachment '{attachment.FileName}'",
                                processed,
                                totalAttachments,
                                SyncProgressLevel.Info,
                                "Attachments"));
                        }
                        else
                        {
                            File.Move(tempPath, targetPath, overwrite: false);
                            downloaded.Add(targetPath);
                            processed++;
                            progress?.Report(new SyncProgress(
                                $"Downloaded '{attachment.FileName}'",
                                processed,
                                totalAttachments,
                                SyncProgressLevel.Info,
                                "Attachments"));
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        DeleteIfExists(tempPath);
                        failed.Add(targetPath);
                        failureDetails.Add(new FailedAttachment(
                            course.Title,
                            lecture.Title,
                            attachment.FileName,
                            attachment.DownloadUrl,
                            targetPath,
                            ex.Message));
                        processed++;
                        progress?.Report(new SyncProgress(
                            $"Warning: Failed to download attachment '{attachment.FileName}' for '{course.Title}' / '{lecture.Title}': {ex.Message}",
                            processed,
                            totalAttachments,
                            SyncProgressLevel.Warning,
                            "Attachments"));
                    }
                }
            }
        }

        return new AttachmentDownloadSummary(downloaded, skipped, failed, failureDetails);
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of partial temp file.
        }
    }
}
