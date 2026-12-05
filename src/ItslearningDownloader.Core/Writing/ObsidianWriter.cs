using System.Globalization;
using System.Text;
using ItslearningDownloader.Configuration;
using ItslearningDownloader.Models;

namespace ItslearningDownloader.Writing;

/// <summary>
/// Writes course and lecture Markdown notes into an Obsidian vault without overwriting existing files.
/// </summary>
public sealed class ObsidianWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly string _vaultPath;

    /// <summary>
    /// Initializes a new <see cref="ObsidianWriter"/> targeting the specified Obsidian vault path.
    /// </summary>
    public ObsidianWriter(string vaultPath)
    {
        _vaultPath = AppConfig.ExpandPath(vaultPath);
    }

    /// <summary>
    /// Gets the expanded absolute path of the target Obsidian vault.
    /// </summary>
    public string VaultPath => _vaultPath;

    /// <summary>
    /// Resolves the target directory path for a course and lecture inside the vault.
    /// </summary>
    public string ResolveLectureDirectory(string courseTitle, string lectureTitle)
    {
        var sanitizedCourse = PathSanitizer.SanitizeSegment(courseTitle);
        var sanitizedLecture = PathSanitizer.SanitizeSegment(lectureTitle);

        var combined = Path.Combine(_vaultPath, sanitizedCourse, sanitizedLecture);
        return EnsureWithinVault(combined);
    }

    /// <summary>
    /// Resolves the target Markdown note path for a course and lecture inside the vault.
    /// </summary>
    public string ResolveNotePath(string courseTitle, string lectureTitle)
    {
        var sanitizedLecture = PathSanitizer.SanitizeSegment(lectureTitle);
        var directory = ResolveLectureDirectory(courseTitle, lectureTitle);
        return EnsureWithinVault(Path.Combine(directory, $"{sanitizedLecture}.md"));
    }

    /// <summary>
    /// Resolves the target attachment file path inside a lecture directory in the vault.
    /// </summary>
    public string ResolveAttachmentPath(string courseTitle, string lectureTitle, string fileName)
    {
        var sanitizedFileName = PathSanitizer.SanitizeFileName(fileName);
        var directory = ResolveLectureDirectory(courseTitle, lectureTitle);
        return EnsureWithinVault(Path.Combine(directory, sanitizedFileName));
    }

    /// <summary>
    /// Builds the Markdown note content including YAML frontmatter for course, lecture, and date.
    /// </summary>
    public static string BuildMarkdownContent(Course course, Lecture lecture)
    {
        ArgumentNullException.ThrowIfNull(course);
        ArgumentNullException.ThrowIfNull(lecture);

        var escapedCourse = EscapeYamlDoubleQuoted(course.Title);
        var escapedLecture = EscapeYamlDoubleQuoted(lecture.Title);
        var dateValue = lecture.Date.HasValue
            ? lecture.Date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "\"\"";

        var builder = new StringBuilder();
        builder.Append(string.Join(
            "\n",
            "---",
            $"course: \"{escapedCourse}\"",
            $"lecture: \"{escapedLecture}\"",
            $"date: {dateValue}",
            "---",
            string.Empty,
            $"# {lecture.Title}",
            string.Empty));

        if (!string.IsNullOrWhiteSpace(lecture.Content))
        {
            var normalizedContent = lecture.Content
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Trim();

            builder.Append('\n');
            builder.Append(normalizedContent);
            builder.Append('\n');
        }

        var attachmentLinks = BuildAttachmentWikiLinks(lecture.Attachments);
        if (attachmentLinks.Count > 0)
        {
            builder.Append("\n## Resources\n\n");
            builder.Append(string.Join("\n", attachmentLinks));
            builder.Append('\n');
        }

        return builder.ToString();
    }

    private string EnsureWithinVault(string candidatePath)
    {
        var fullPath = Path.GetFullPath(candidatePath);
        var trimmedVault = Path.TrimEndingDirectorySeparator(_vaultPath);
        var vaultPrefix = trimmedVault + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(vaultPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Resolved path '{fullPath}' escapes the configured vault '{_vaultPath}'.");
        }

        return fullPath;
    }

    private static List<string> BuildAttachmentWikiLinks(IReadOnlyList<Attachment>? attachments)
    {
        var links = new List<string>();
        if (attachments is null || attachments.Count == 0)
        {
            return links;
        }

        var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var attachment in attachments)
        {
            if (string.IsNullOrWhiteSpace(attachment.FileName))
            {
                continue;
            }

            var sanitizedFileName = PathSanitizer.SanitizeFileName(attachment.FileName);
            if (seenFileNames.Add(sanitizedFileName))
            {
                links.Add($"- [[{sanitizedFileName}]]");
            }
        }

        return links;
    }

    /// <summary>
    /// Creates Markdown files for all lectures in the given courses, skipping any files that already exist.
    /// </summary>
    public WriteSummary WriteCourses(IEnumerable<Course> courses)
    {
        ArgumentNullException.ThrowIfNull(courses);

        var created = new List<string>();
        var skipped = new List<string>();

        foreach (var course in courses)
        {
            foreach (var lecture in course.Lectures)
            {
                var filePath = ResolveNotePath(course.Title, lecture.Title);
                if (File.Exists(filePath))
                {
                    skipped.Add(filePath);
                    continue;
                }

                var directory = Path.GetDirectoryName(filePath)!;
                Directory.CreateDirectory(directory);

                var content = BuildMarkdownContent(course, lecture);
                try
                {
                    using var stream = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    using var writer = new StreamWriter(stream, Utf8NoBom);
                    writer.NewLine = "\n";
                    writer.Write(content);
                    created.Add(filePath);
                }
                catch (IOException) when (File.Exists(filePath))
                {
                    skipped.Add(filePath);
                }
            }
        }

        return new WriteSummary(created, skipped);
    }

    private static string EscapeYamlDoubleQuoted(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
    }
}
