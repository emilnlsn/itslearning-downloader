using ItslearningDownloader.Auth;
using ItslearningDownloader.Configuration;
using ItslearningDownloader.Fetching;
using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

if (!CliOptions.TryParse(args, out var options, out var parseError))
{
    Console.Error.WriteLine($"Error: {parseError}");
    PrintUsage(Console.Error);
    return 2;
}

if (options.ShowHelp)
{
    PrintUsage(Console.Out);
    return 0;
}

using var cts = new CancellationTokenSource();
ConsoleCancelEventHandler cancelHandler = (_, e) =>
{
    if (!cts.IsCancellationRequested)
    {
        e.Cancel = true;
        Console.Error.WriteLine("Cancelling...");
        cts.Cancel();
    }
};
Console.CancelKeyPress += cancelHandler;

var progress = new ConsoleSyncProgress();

try
{
    if (options.InstallBrowser)
    {
        await PlaywrightBrowserHelper.InstallChromiumAsync(progress, cts.Token);
        return 0;
    }

    if (options.Login)
    {
        var authService = AuthService.FromEnvironment();
        var savedPath = await authService.LoginAsync(progress, cts.Token);
        Console.WriteLine($"Saved authentication session to {savedPath}");
        return 0;
    }

    var config = AppConfig.LoadFromEnvironment();
    var writer = new ObsidianWriter(config.ObsidianVaultPath);
    var includeAttachmentLinks = !options.SkipAttachments;
    var createdFiles = new List<string>();
    var skippedFiles = new List<string>();

    ItslearningCourseFetcher? liveFetcher = options.Mock
        ? null
        : new ItslearningCourseFetcher(
            AuthService.FromEnvironment(),
            options.AllCourses,
            options.SkipAttachments ? null : writer.VaultPath,
            options.CourseFilter,
            progress,
            onCourseCompleted: course =>
            {
                var courseSummary = writer.WriteCourses([course], includeAttachmentLinks);
                createdFiles.AddRange(courseSummary.CreatedFiles);
                skippedFiles.AddRange(courseSummary.SkippedFiles);
            });

    IReadOnlyList<Course> courses;
    if (liveFetcher is not null)
    {
        courses = await liveFetcher.FetchCoursesAsync(cts.Token);
    }
    else
    {
        courses = await new MockCourseFetcher().FetchCoursesAsync(cts.Token);
        if (!string.IsNullOrWhiteSpace(options.CourseFilter))
        {
            courses = courses
                .Where(c => c.Title.Contains(options.CourseFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var mockSummary = writer.WriteCourses(courses, includeAttachmentLinks);
        createdFiles.AddRange(mockSummary.CreatedFiles);
        skippedFiles.AddRange(mockSummary.SkippedFiles);
    }

    var totalLectures = courses.Sum(course => course.Lectures.Count);

    Console.WriteLine($"Vault: {writer.VaultPath}");
    Console.WriteLine($"Fetched {courses.Count} course(s) with {totalLectures} lecture(s).");
    Console.WriteLine($"Created {createdFiles.Count} note(s), skipped {skippedFiles.Count} existing note(s).");

    var hasFailedAttachments = false;
    if (liveFetcher?.LastDownloadSummary is { } downloads)
    {
        Console.WriteLine(
            $"Attachments: {downloads.DownloadedFiles.Count} downloaded, {downloads.SkippedFiles.Count} skipped, {downloads.FailedFiles.Count} failed.");

        if (downloads.FailedFiles.Count > 0)
        {
            hasFailedAttachments = true;
            Console.Error.WriteLine("Failed attachments:");
            if (downloads.Failures.Count > 0)
            {
                foreach (var failure in downloads.Failures)
                {
                    Console.Error.WriteLine(
                        $"  - {failure.FileName} ({failure.CourseTitle} / {failure.LectureTitle}): {failure.Reason}");
                }
            }
            else
            {
                foreach (var path in downloads.FailedFiles)
                {
                    Console.Error.WriteLine($"  - {path}");
                }
            }
        }
    }

    if (!options.Mock && !options.AllCourses)
    {
        Console.WriteLine("Note: Only starred courses were fetched. Pass --all-courses to include unstarred courses.");
    }

    foreach (var path in createdFiles)
    {
        Console.WriteLine($"  [created] {path}");
    }

    foreach (var path in skippedFiles)
    {
        Console.WriteLine($"  [skipped] {path}");
    }

    return hasFailedAttachments ? 1 : 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Operation cancelled.");
    return 130;
}
catch (Exception ex) when (PlaywrightBrowserHelper.IsMissingBrowserException(ex))
{
    Console.Error.WriteLine(
        "Playwright Chromium browser is not installed. Run with --install-browser to install it.");
    return 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}
finally
{
    Console.CancelKeyPress -= cancelHandler;
}

static void PrintUsage(TextWriter output)
{
    output.WriteLine("Usage: ItslearningDownloader [options]");
    output.WriteLine();
    output.WriteLine("Options:");
    output.WriteLine("  -h, --help             Show this help message and exit");
    output.WriteLine("  --install-browser      Install the Playwright Chromium browser binary");
    output.WriteLine("  --login                Launch Chromium for interactive SSO login");
    output.WriteLine("  --mock                 Use mock course data instead of live itslearning");
    output.WriteLine("  --all-courses          Include unstarred courses as well as starred courses");
    output.WriteLine("  --skip-attachments     Skip downloading attachments and omit attachment links");
    output.WriteLine("  --course <filter>      Filter courses by title substring");
}

internal sealed record CliOptions(
    bool ShowHelp,
    bool InstallBrowser,
    bool Login,
    bool Mock,
    bool AllCourses,
    bool SkipAttachments,
    string? CourseFilter)
{
    public static bool TryParse(string[] args, out CliOptions options, out string? error)
    {
        var showHelp = false;
        var installBrowser = false;
        var login = false;
        var mock = false;
        var allCourses = false;
        var skipAttachments = false;
        string? courseFilter = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase))
            {
                showHelp = true;
            }
            else if (string.Equals(arg, "--install-browser", StringComparison.OrdinalIgnoreCase))
            {
                installBrowser = true;
            }
            else if (string.Equals(arg, "--login", StringComparison.OrdinalIgnoreCase))
            {
                login = true;
            }
            else if (string.Equals(arg, "--mock", StringComparison.OrdinalIgnoreCase))
            {
                mock = true;
            }
            else if (string.Equals(arg, "--all-courses", StringComparison.OrdinalIgnoreCase))
            {
                allCourses = true;
            }
            else if (string.Equals(arg, "--skip-attachments", StringComparison.OrdinalIgnoreCase))
            {
                skipAttachments = true;
            }
            else if (string.Equals(arg, "--course", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length)
                {
                    options = default!;
                    error = "Missing value for --course.";
                    return false;
                }

                var next = args[++i];
                if (string.IsNullOrWhiteSpace(next) || next.StartsWith("--", StringComparison.Ordinal))
                {
                    options = default!;
                    error = $"Invalid value '{next}' for --course.";
                    return false;
                }

                courseFilter = next;
            }
            else
            {
                options = default!;
                error = $"Unknown argument '{arg}'.";
                return false;
            }
        }

        options = new CliOptions(showHelp, installBrowser, login, mock, allCourses, skipAttachments, courseFilter);
        error = null;
        return true;
    }
}

internal sealed class ConsoleSyncProgress : IProgress<SyncProgress>
{
    public void Report(SyncProgress value)
    {
        if (value.Level is SyncProgressLevel.Warning or SyncProgressLevel.Error)
        {
            Console.Error.WriteLine(value.Message);
        }
        else
        {
            Console.WriteLine(value.Message);
        }
    }
}
