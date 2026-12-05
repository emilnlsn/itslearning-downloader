using System.Text;

namespace ItslearningDownloader.Writing;

/// <summary>
/// Sanitizes course and lecture titles into safe cross-platform filesystem folder and file names.
/// </summary>
public static class PathSanitizer
{
    private static readonly HashSet<char> InvalidChars = BuildInvalidCharSet();

    private static HashSet<char> BuildInvalidCharSet()
    {
        var chars = new HashSet<char>(['/', '\\', ':', '*', '?', '"', '<', '>', '|']);
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            chars.Add(ch);
        }

        return chars;
    }

    /// <summary>
    /// Sanitizes a single path segment by replacing invalid characters, collapsing whitespace,
    /// trimming trailing spaces and dots, and falling back to "Untitled" when empty.
    /// </summary>
    public static string SanitizeSegment(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Untitled";
        }

        var builder = new StringBuilder(name.Length);
        var previousWasSpace = false;

        foreach (var ch in name)
        {
            if (InvalidChars.Contains(ch) || char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                    previousWasSpace = true;
                }
            }
            else
            {
                builder.Append(ch);
                previousWasSpace = false;
            }
        }

        var sanitized = builder.ToString().Trim().TrimEnd(' ', '.').TrimStart(' ');
        if (string.IsNullOrEmpty(sanitized) || sanitized == "." || sanitized == "..")
        {
            return "Untitled";
        }

        return sanitized;
    }

    /// <summary>
    /// Sanitizes a file name while preserving a valid file extension when present.
    /// </summary>
    public static string SanitizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Untitled";
        }

        var trimmed = fileName.Trim().TrimEnd(' ', '.');
        if (string.IsNullOrEmpty(trimmed))
        {
            return "Untitled";
        }

        var rawExt = Path.GetExtension(trimmed);
        if (IsValidExtension(rawExt))
        {
            var stem = trimmed[..^rawExt.Length];
            var sanitizedStem = SanitizeSegment(stem);
            return $"{sanitizedStem}{rawExt}";
        }

        return SanitizeSegment(trimmed);
    }

    private static bool IsValidExtension(string extension)
    {
        if (extension.Length <= 1)
        {
            return false;
        }

        foreach (var ch in extension.AsSpan(1))
        {
            if (InvalidChars.Contains(ch) || char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                return false;
            }
        }

        return true;
    }
}
