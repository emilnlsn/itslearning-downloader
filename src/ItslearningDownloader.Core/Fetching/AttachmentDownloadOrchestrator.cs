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
    public static Task<AttachmentDownloadSummary> DownloadAllAsync(
        IEnumerable<Course> courses,
        ObsidianWriter writer,
        Func<Attachment, string, CancellationToken, Task> downloadToTempFileAsync,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(downloadToTempFileAsync);

        return DownloadAllAsync(
            courses,
            writer,
            async (attachment, tempPath, ct) =>
            {
                await downloadToTempFileAsync(attachment, tempPath, ct).ConfigureAwait(false);
                return (string?)null;
            },
            progress,
            cancellationToken);
    }

    /// <summary>
    /// Downloads missing attachments for the given courses into their lecture folders, skipping files that already exist
    /// and optionally restoring missing file extensions from server-suggested file names.
    /// </summary>
    public static async Task<AttachmentDownloadSummary> DownloadAllAsync(
        IEnumerable<Course> courses,
        ObsidianWriter writer,
        Func<Attachment, string, CancellationToken, Task<string?>> downloadToTempFileAsync,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default,
        Action<Course, Lecture, Attachment, string>? onFileNameResolved = null,
        Func<int, int, (int Current, int Total)>? progressMapper = null)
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

                    string? targetPath = null;
                    string? tempPath = null;
                    string? directory = null;
                    var directoryExisted = true;

                    try
                    {
                        targetPath = writer.ResolveAttachmentPath(course.Title, lecture.Title, attachment.FileName);
                        if (File.Exists(targetPath))
                        {
                            skipped.Add(targetPath);
                            processed++;
                            ReportMappedProgress(
                                progress,
                                $"Skipped existing attachment '{attachment.FileName}'",
                                processed,
                                totalAttachments,
                                SyncProgressLevel.Info,
                                progressMapper);
                            continue;
                        }

                        directory = Path.GetDirectoryName(targetPath)!;
                        directoryExisted = Directory.Exists(directory);
                        Directory.CreateDirectory(directory);

                        tempPath = $"{targetPath}.{Guid.NewGuid():N}.part";

                        ReportMappedProgress(
                            progress,
                            $"Downloading '{attachment.FileName}' ({course.Title})...",
                            processed,
                            totalAttachments,
                            SyncProgressLevel.Info,
                            progressMapper);

                        var suggestedFileName = await downloadToTempFileAsync(attachment, tempPath, cancellationToken)
                            .ConfigureAwait(false);

                        if (!File.Exists(tempPath))
                        {
                            throw new IOException("Downloader did not produce a file.");
                        }

                        var effectiveFileName = attachment.FileName;
                        var finalTargetPath = targetPath;
                        if (!string.IsNullOrWhiteSpace(suggestedFileName) &&
                            !PathSanitizer.HasValidExtension(attachment.FileName))
                        {
                            var mergedName = MergeMissingExtension(attachment.FileName, suggestedFileName);
                            if (!string.Equals(mergedName, attachment.FileName, StringComparison.Ordinal))
                            {
                                effectiveFileName = mergedName;
                                finalTargetPath = writer.ResolveAttachmentPath(course.Title, lecture.Title, effectiveFileName);
                                onFileNameResolved?.Invoke(course, lecture, attachment, effectiveFileName);
                            }
                        }

                        if (File.Exists(finalTargetPath))
                        {
                            DeleteIfExists(tempPath);
                            skipped.Add(finalTargetPath);
                            processed++;
                            ReportMappedProgress(
                                progress,
                                $"Skipped existing attachment '{effectiveFileName}'",
                                processed,
                                totalAttachments,
                                SyncProgressLevel.Info,
                                progressMapper);
                        }
                        else
                        {
                            try
                            {
                                File.Move(tempPath, finalTargetPath, overwrite: false);
                                downloaded.Add(finalTargetPath);
                                processed++;
                                ReportMappedProgress(
                                    progress,
                                    $"Downloaded '{effectiveFileName}'",
                                    processed,
                                    totalAttachments,
                                    SyncProgressLevel.Info,
                                    progressMapper);
                            }
                            catch (IOException) when (File.Exists(finalTargetPath))
                            {
                                DeleteIfExists(tempPath);
                                skipped.Add(finalTargetPath);
                                processed++;
                                ReportMappedProgress(
                                    progress,
                                    $"Skipped existing attachment '{effectiveFileName}'",
                                    processed,
                                    totalAttachments,
                                    SyncProgressLevel.Info,
                                    progressMapper);
                            }
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        if (tempPath is not null)
                        {
                            DeleteIfExists(tempPath);
                        }

                        if (!directoryExisted && directory is not null)
                        {
                            DeleteEmptyDirectoryIfCreated(directory);
                        }

                        var recordedTargetPath = targetPath ?? attachment.FileName;
                        failed.Add(recordedTargetPath);
                        failureDetails.Add(new FailedAttachment(
                            course.Title,
                            lecture.Title,
                            attachment.FileName,
                            attachment.DownloadUrl,
                            recordedTargetPath,
                            ex.Message));
                        processed++;
                        ReportMappedProgress(
                            progress,
                            $"Warning: Failed to download attachment '{attachment.FileName}' for '{course.Title}' / '{lecture.Title}': {ex.Message}",
                            processed,
                            totalAttachments,
                            SyncProgressLevel.Warning,
                            progressMapper);
                    }
                }
            }
        }

        return new AttachmentDownloadSummary(downloaded, skipped, failed, failureDetails);
    }

    /// <summary>
    /// Extracts a file name from an HTTP <c>Content-Disposition</c> header value, preferring RFC 5987 <c>filename*</c>.
    /// </summary>
    public static string? TryExtractFileNameFromContentDisposition(string? contentDisposition)
    {
        if (string.IsNullOrWhiteSpace(contentDisposition))
        {
            return null;
        }

        string? fallbackName = null;
        foreach (var rawPart in contentDisposition.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eqIndex = rawPart.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            var key = rawPart[..eqIndex].Trim();
            var value = rawPart[(eqIndex + 1)..].Trim();

            if (string.Equals(key, "filename*", StringComparison.OrdinalIgnoreCase))
            {
                var unquoted = value.Trim('"');
                var firstQuote = unquoted.IndexOf('\'');
                var secondQuote = firstQuote >= 0 ? unquoted.IndexOf('\'', firstQuote + 1) : -1;
                var encodedPart = secondQuote >= 0 ? unquoted[(secondQuote + 1)..] : unquoted;
                try
                {
                    var decoded = Uri.UnescapeDataString(encodedPart).Trim();
                    if (!string.IsNullOrWhiteSpace(decoded))
                    {
                        return Path.GetFileName(decoded);
                    }
                }
                catch (UriFormatException)
                {
                    // Ignore malformed percent-encoding and fall back to filename=.
                }
            }
            else if (string.Equals(key, "filename", StringComparison.OrdinalIgnoreCase))
            {
                var unquoted = value.Trim('"').Trim();
                if (!string.IsNullOrWhiteSpace(unquoted))
                {
                    fallbackName = Path.GetFileName(unquoted);
                }
            }
        }

        return string.IsNullOrWhiteSpace(fallbackName) ? null : fallbackName;
    }

    /// <summary>
    /// Appends a valid extension from <paramref name="serverFileName"/> when <paramref name="plannedFileName"/> has no valid extension.
    /// </summary>
    public static string MergeMissingExtension(string plannedFileName, string? serverFileName)
    {
        if (string.IsNullOrWhiteSpace(plannedFileName) ||
            PathSanitizer.HasValidExtension(plannedFileName) ||
            string.IsNullOrWhiteSpace(serverFileName))
        {
            return plannedFileName;
        }

        var trimmedServer = serverFileName.Trim().TrimEnd(' ', '.');
        var serverExtension = Path.GetExtension(trimmedServer);
        if (!PathSanitizer.HasValidExtension($"file{serverExtension}"))
        {
            return plannedFileName;
        }

        var stem = plannedFileName.Trim().TrimEnd(' ', '.');
        return string.IsNullOrEmpty(stem) ? plannedFileName : $"{stem}{serverExtension}";
    }

    private static void ReportMappedProgress(
        IProgress<SyncProgress>? progress,
        string message,
        int current,
        int total,
        SyncProgressLevel level,
        Func<int, int, (int Current, int Total)>? mapper)
    {
        if (progress is null)
        {
            return;
        }

        var (mappedCurrent, mappedTotal) = mapper is not null
            ? mapper(current, total)
            : (current, total);

        progress.Report(new SyncProgress(message, mappedCurrent, mappedTotal, level, "Attachments"));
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

    private static void DeleteEmptyDirectoryIfCreated(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch
        {
            // Best-effort cleanup of empty directory.
        }
    }
}
