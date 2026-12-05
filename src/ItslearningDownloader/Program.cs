using ItslearningDownloader.Auth;
using ItslearningDownloader.Configuration;
using ItslearningDownloader.Fetching;
using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

var progress = new ConsoleSyncProgress();

var useLogin = args.Any(arg => string.Equals(arg, "--login", StringComparison.OrdinalIgnoreCase));
if (useLogin)
{
    var authService = AuthService.FromEnvironment();
    var savedPath = await authService.LoginAsync(progress);
    Console.WriteLine($"Saved authentication session to {savedPath}");
    return;
}

var useMock = args.Any(arg => string.Equals(arg, "--mock", StringComparison.OrdinalIgnoreCase));
var includeAllCourses = args.Any(arg => string.Equals(arg, "--all-courses", StringComparison.OrdinalIgnoreCase));
var skipAttachments = args.Any(arg => string.Equals(arg, "--skip-attachments", StringComparison.OrdinalIgnoreCase));
string? courseFilter = null;
for (var i = 0; i < args.Length - 1; i++)
{
    if (string.Equals(args[i], "--course", StringComparison.OrdinalIgnoreCase))
    {
        courseFilter = args[i + 1];
        break;
    }
}

var config = AppConfig.LoadFromEnvironment();
var writer = new ObsidianWriter(config.ObsidianVaultPath);
ItslearningCourseFetcher? liveFetcher = useMock
    ? null
    : new ItslearningCourseFetcher(
        AuthService.FromEnvironment(),
        includeAllCourses,
        skipAttachments ? null : writer.VaultPath,
        courseFilter,
        progress);
ICourseFetcher fetcher = liveFetcher is not null ? liveFetcher : new MockCourseFetcher();

var courses = await fetcher.FetchCoursesAsync();
var summary = writer.WriteCourses(courses);
var totalLectures = courses.Sum(course => course.Lectures.Count);

Console.WriteLine($"Vault: {writer.VaultPath}");
Console.WriteLine($"Fetched {courses.Count} course(s) with {totalLectures} lecture(s).");
Console.WriteLine($"Created {summary.CreatedFiles.Count} note(s), skipped {summary.SkippedFiles.Count} existing note(s).");

if (liveFetcher?.LastDownloadSummary is { } downloads)
{
    Console.WriteLine(
        $"Attachments: {downloads.DownloadedFiles.Count} downloaded, {downloads.SkippedFiles.Count} skipped, {downloads.FailedFiles.Count} failed.");
}

if (!useMock && !includeAllCourses && courseFilter is null)
{
    Console.WriteLine("Note: Only starred courses were fetched. Pass --all-courses to include unstarred courses.");
}

foreach (var path in summary.CreatedFiles)
{
    Console.WriteLine($"  [created] {path}");
}

foreach (var path in summary.SkippedFiles)
{
    Console.WriteLine($"  [skipped] {path}");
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
