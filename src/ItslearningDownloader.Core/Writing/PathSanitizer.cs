using System.Text;

namespace ItslearningDownloader.Writing;

/// <summary>
/// Sanitizes course and lecture titles into safe cross-platform filesystem folder and file names.
/// </summary>
public static class PathSanitizer
{
    /// <summary>
    /// Maximum character length for a single sanitized folder or file name segment.
    /// </summary>
    public const int MaxSegmentLength = 120;

    private const int MaxExtensionLength = 20;

    private static readonly HashSet<char> InvalidChars = BuildInvalidCharSet();

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static HashSet<char> BuildInvalidCharSet()
    {
        var chars = new HashSet<char>(['/', '\\', ':', '*', '?', '"', '<', '>', '|', '[', ']', '#', '^']);
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            chars.Add(ch);
        }

        return chars;
    }

    /// <summary>
    /// Sanitizes a single path segment by replacing invalid characters, collapsing whitespace,
    /// trimming trailing spaces and dots, enforcing safe length and Windows reserved names,
    /// and falling back to "Untitled" when empty.
    /// </summary>
    public static string SanitizeSegment(string? name)
    {
        return SanitizeSegmentCore(name, MaxSegmentLength);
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
            var maxStemLength = Math.Max(1, MaxSegmentLength - rawExt.Length);
            var sanitizedStem = SanitizeSegmentCore(stem, maxStemLength);
            return $"{sanitizedStem}{rawExt}";
        }

        return SanitizeSegmentCore(trimmed, MaxSegmentLength);
    }

    /// <summary>
    /// Determines whether the given file name ends with a valid extension.
    /// </summary>
    public static bool HasValidExtension(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var trimmed = fileName.Trim().TrimEnd(' ', '.');
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        return IsValidExtension(Path.GetExtension(trimmed));
    }

    private static string SanitizeSegmentCore(string? name, int maxLength)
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
        if (sanitized.Length > maxLength)
        {
            var cutLength = maxLength;
            if (cutLength > 0 && char.IsHighSurrogate(sanitized[cutLength - 1]))
            {
                cutLength--;
            }

            sanitized = sanitized[..cutLength].TrimEnd(' ', '.');
        }

        if (string.IsNullOrEmpty(sanitized) || sanitized == "." || sanitized == "..")
        {
            return "Untitled";
        }

        if (WindowsReservedNames.Contains(sanitized))
        {
            sanitized += "_";
        }

        return sanitized;
    }

    private static bool IsValidExtension(string extension)
    {
        if (extension.Length <= 1 || extension.Length > MaxExtensionLength)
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
