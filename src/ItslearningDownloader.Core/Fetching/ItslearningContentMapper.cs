using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Fetching;

public sealed record CourseCardsResponseDto(IReadOnlyList<CourseCardDto>? EntityArray, int Total);

public sealed record CourseCardDto(int CourseId, string? Title, string? FriendlyName, bool IsFavouriteCourse);

public sealed record PlansResponseDto(IReadOnlyList<PlanDto>? EntityArray, int Total);

public sealed record PlanDto(
    int Id,
    string? Title,
    string? Description,
    string? DisplayDescription,
    string? Start,
    string? Stop,
    JsonElement? Topic,
    IReadOnlyList<PlanElementDto>? Elements);

public sealed record PlanElementDto(
    int Id,
    string? Title,
    string? TypeName,
    string? PlanPageUrl,
    string? Url,
    int LearningToolId = 0);

/// <summary>
/// Parses itslearning REST API JSON payloads and maps them to domain <see cref="Course"/> and <see cref="Lecture"/> models.
/// </summary>
public static partial class ItslearningContentMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static CourseCardsResponseDto ParseCourseCards(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<CourseCardsResponseDto>(json, JsonOptions)
            ?? new CourseCardsResponseDto([], 0);
    }

    public static PlansResponseDto ParsePlans(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<PlansResponseDto>(json, JsonOptions)
            ?? new PlansResponseDto([], 0);
    }

    public static string? ExtractTopicName(JsonElement? topic)
    {
        if (!topic.HasValue)
        {
            return null;
        }

        var element = topic.Value;
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var text = element.GetString()?.Trim();
                return string.IsNullOrWhiteSpace(text) ? null : text;

            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (string.Equals(property.Name, "name", StringComparison.OrdinalIgnoreCase) &&
                        property.Value.ValueKind == JsonValueKind.String)
                    {
                        var name = property.Value.GetString()?.Trim();
                        return string.IsNullOrWhiteSpace(name) ? null : name;
                    }
                }

                return null;

            default:
                return null;
        }
    }

    public static string FormatLectureTitle(string? planTitle, string? topicName)
    {
        var trimmedPlan = planTitle?.Trim() ?? string.Empty;
        var trimmedTopic = topicName?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(trimmedPlan))
        {
            return string.IsNullOrEmpty(trimmedTopic) ? "Untitled Lecture" : trimmedTopic;
        }

        if (!string.IsNullOrEmpty(trimmedTopic) &&
            !string.Equals(trimmedPlan, trimmedTopic, StringComparison.OrdinalIgnoreCase) &&
            !trimmedPlan.Contains(trimmedTopic, StringComparison.OrdinalIgnoreCase))
        {
            return $"{trimmedTopic} - {trimmedPlan}";
        }

        return trimmedPlan;
    }

    public static DateOnly? ParsePlanDate(string? isoTimestamp) =>
        ParsePlanDate(isoTimestamp, targetTimeZone: null);

    public static DateOnly? ParsePlanDate(string? isoTimestamp, TimeZoneInfo? targetTimeZone)
    {
        if (string.IsNullOrWhiteSpace(isoTimestamp))
        {
            return null;
        }

        var trimmed = isoTimestamp.Trim();
        if (DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var pureDate))
        {
            return pureDate;
        }

        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            if (trimmed.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
                trimmed.EndsWith("+00:00", StringComparison.Ordinal) ||
                trimmed.EndsWith("-00:00", StringComparison.Ordinal))
            {
                var converted = TimeZoneInfo.ConvertTime(dto, targetTimeZone ?? TimeZoneInfo.Local);
                return DateOnly.FromDateTime(converted.Date);
            }

            return DateOnly.FromDateTime(dto.Date);
        }

        return null;
    }

    public static string HtmlToMarkdown(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var text = ScriptStyleBlockRegex().Replace(raw, string.Empty);
        text = LineBreakRegex().Replace(text, "\n");
        text = OrderedListBlockRegex().Replace(text, m =>
        {
            var index = 0;
            return ListItemOpenRegex().Replace(m.Value, _ => $"\n{++index}. ");
        });
        text = ListContainerOpenRegex().Replace(text, "\n");
        text = ListItemOpenRegex().Replace(text, "\n- ");
        text = ParagraphCloseRegex().Replace(text, "\n\n");
        text = ListOrRowCloseRegex().Replace(text, "\n");
        text = StrongTagRegex().Replace(text, m => WrapInline(m.Groups[1].Value, "**"));
        text = EmphasisTagRegex().Replace(text, m => WrapInline(m.Groups[1].Value, "*"));
        text = AnchorTagRegex().Replace(text, FormatAnchorAsMarkdown);
        text = AnyTagRegex().Replace(text, string.Empty);

        text = WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        var lines = text.Split('\n').Select(line => line.TrimEnd());
        text = string.Join("\n", lines);
        text = MultiNewlineRegex().Replace(text, "\n\n");

        return text.Trim();
    }

    public static bool IsFileAttachment(PlanElementDto element)
    {
        ArgumentNullException.ThrowIfNull(element);

        if (string.IsNullOrWhiteSpace(element.Title))
        {
            return false;
        }

        var isFileType = string.Equals(element.TypeName?.Trim(), "File", StringComparison.OrdinalIgnoreCase) ||
                         element.LearningToolId == 5009;
        if (!isFileType)
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(element.Url) || !string.IsNullOrWhiteSpace(element.PlanPageUrl);
    }

    public static IReadOnlyList<Attachment> ExtractAttachments(PlanDto plan, Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(baseUrl);

        if (plan.Elements is null || plan.Elements.Count == 0)
        {
            return [];
        }

        var attachments = new List<Attachment>();
        var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var element in plan.Elements)
        {
            if (!IsFileAttachment(element))
            {
                continue;
            }

            var downloadUrl = ResolveElementUrl(baseUrl, element.Url)
                ?? ResolveElementUrl(baseUrl, element.PlanPageUrl);
            if (downloadUrl is null)
            {
                continue;
            }

            var sanitizedName = PathSanitizer.SanitizeFileName(element.Title);
            var uniqueName = EnsureUniqueFileName(sanitizedName, seenFileNames);
            attachments.Add(new Attachment(uniqueName, downloadUrl));
        }

        return attachments;
    }

    public static string? BuildLectureContent(PlanDto plan, Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(baseUrl);

        var rawDescription = !string.IsNullOrWhiteSpace(plan.DisplayDescription)
            ? plan.DisplayDescription
            : plan.Description;
        var description = HtmlToMarkdown(rawDescription);

        var activityLines = new List<string>();
        if (plan.Elements is not null)
        {
            foreach (var element in plan.Elements)
            {
                if (IsFileAttachment(element))
                {
                    continue;
                }

                var title = NormalizeInlineText(element.Title);
                if (string.IsNullOrWhiteSpace(title))
                {
                    continue;
                }

                var typeName = NormalizeInlineText(element.TypeName);
                var linkUrl = ResolveElementUrl(baseUrl, element.PlanPageUrl)
                    ?? ResolveElementUrl(baseUrl, element.Url);

                var label = linkUrl is not null
                    ? $"[{EscapeMarkdownLinkText(title)}]({EscapeMarkdownLinkUrl(linkUrl)})"
                    : title;

                activityLines.Add(!string.IsNullOrWhiteSpace(typeName)
                    ? $"- **{typeName}:** {label}"
                    : $"- {label}");
            }
        }

        var sections = new List<string>();
        if (!string.IsNullOrWhiteSpace(description))
        {
            sections.Add(description);
        }

        if (activityLines.Count > 0)
        {
            sections.Add($"## Links & Activities\n\n{string.Join("\n", activityLines)}");
        }

        return sections.Count > 0 ? string.Join("\n\n", sections) : null;
    }

    public static string ResolveCourseTitle(CourseCardDto courseCard)
    {
        ArgumentNullException.ThrowIfNull(courseCard);

        return !string.IsNullOrWhiteSpace(courseCard.FriendlyName)
            ? courseCard.FriendlyName.Trim()
            : !string.IsNullOrWhiteSpace(courseCard.Title)
                ? courseCard.Title.Trim()
                : $"Course {courseCard.CourseId}";
    }

    public static string EnsureUniqueCourseTitle(
        string baseTitle,
        int courseId,
        HashSet<string> seenSanitizedCourseTitles)
    {
        ArgumentNullException.ThrowIfNull(seenSanitizedCourseTitles);

        if (seenSanitizedCourseTitles.Add(PathSanitizer.SanitizeSegment(baseTitle)))
        {
            return baseTitle;
        }

        var idQualified = $"{baseTitle} ({courseId})";
        if (seenSanitizedCourseTitles.Add(PathSanitizer.SanitizeSegment(idQualified)))
        {
            return idQualified;
        }

        var counter = 2;
        while (true)
        {
            var candidate = $"{idQualified} ({counter})";
            if (seenSanitizedCourseTitles.Add(PathSanitizer.SanitizeSegment(candidate)))
            {
                return candidate;
            }

            counter++;
        }
    }

    public static Course MapCourse(CourseCardDto courseCard, IEnumerable<PlanDto> plans, Uri baseUrl)
        => MapCourse(courseCard, plans, baseUrl, resolvedCourseTitle: null);

    public static Course MapCourse(
        CourseCardDto courseCard,
        IEnumerable<PlanDto> plans,
        Uri baseUrl,
        string? resolvedCourseTitle)
    {
        ArgumentNullException.ThrowIfNull(courseCard);
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(baseUrl);

        var courseTitle = string.IsNullOrWhiteSpace(resolvedCourseTitle)
            ? ResolveCourseTitle(courseCard)
            : resolvedCourseTitle.Trim();

        var lectures = new List<Lecture>();
        var seenSanitizedTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var plan in plans)
        {
            var topicName = ExtractTopicName(plan.Topic);
            var baseTitle = FormatLectureTitle(plan.Title, topicName);
            var date = ParsePlanDate(plan.Start);
            var content = BuildLectureContent(plan, baseUrl);
            var attachments = ExtractAttachments(plan, baseUrl);
            var uniqueTitle = EnsureUniqueTitle(baseTitle, date, seenSanitizedTitles);

            lectures.Add(new Lecture(uniqueTitle, date, content, attachments.Count > 0 ? attachments : null));
        }

        return new Course(courseTitle, lectures);
    }

    private static string EnsureUniqueFileName(string sanitizedFileName, HashSet<string> seenFileNames)
    {
        if (seenFileNames.Add(sanitizedFileName))
        {
            return sanitizedFileName;
        }

        var extension = Path.GetExtension(sanitizedFileName);
        var stem = string.IsNullOrEmpty(extension)
            ? sanitizedFileName
            : sanitizedFileName[..^extension.Length];

        var counter = 2;
        while (true)
        {
            var candidate = $"{stem} ({counter}){extension}";
            if (seenFileNames.Add(candidate))
            {
                return candidate;
            }

            counter++;
        }
    }

    private static string EnsureUniqueTitle(string baseTitle, DateOnly? date, HashSet<string> seenSanitizedTitles)
    {
        if (seenSanitizedTitles.Add(PathSanitizer.SanitizeSegment(baseTitle)))
        {
            return baseTitle;
        }

        if (date.HasValue)
        {
            var datedTitle = $"{baseTitle} ({date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})";
            if (seenSanitizedTitles.Add(PathSanitizer.SanitizeSegment(datedTitle)))
            {
                return datedTitle;
            }
        }

        var counter = 2;
        while (true)
        {
            var numberedBase = date.HasValue
                ? $"{baseTitle} ({date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}) ({counter})"
                : $"{baseTitle} ({counter})";

            if (seenSanitizedTitles.Add(PathSanitizer.SanitizeSegment(numberedBase)))
            {
                return numberedBase;
            }

            counter++;
        }
    }

    private static string? ResolveElementUrl(Uri baseUrl, string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        return Uri.TryCreate(baseUrl, rawUrl.Trim(), out var resolved)
            ? resolved.ToString()
            : null;
    }

    private static string EscapeMarkdownLinkText(string text)
    {
        return text
            .Replace("[", "\\[", StringComparison.Ordinal)
            .Replace("]", "\\]", StringComparison.Ordinal);
    }

    private static string EscapeMarkdownLinkUrl(string url)
    {
        return url
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal)
            .Replace(" ", "%20", StringComparison.Ordinal)
            .Replace("(", "%28", StringComparison.Ordinal)
            .Replace(")", "%29", StringComparison.Ordinal);
    }

    private static string NormalizeInlineText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return value
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
    }

    private static string FormatAnchorAsMarkdown(Match match)
    {
        var rawHref = match.Groups[1].Success
            ? match.Groups[1].Value
            : match.Groups[2].Success
                ? match.Groups[2].Value
                : match.Groups[3].Value;

        var innerText = AnyTagRegex().Replace(match.Groups[4].Value, string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(innerText))
        {
            return string.Empty;
        }

        var decodedHref = WebUtility.HtmlDecode(rawHref).Trim();
        if (!IsSafeMarkdownHref(decodedHref))
        {
            return innerText;
        }

        return $"[{EscapeMarkdownLinkText(innerText)}]({EscapeMarkdownLinkUrl(decodedHref)})";
    }

    private static bool IsSafeMarkdownHref(string href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return false;
        }

        if (href.StartsWith('/') && !href.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(href, UriKind.Absolute, out var uri) &&
               (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
    }

    private static string WrapInline(string inner, string marker)
    {
        if (string.IsNullOrWhiteSpace(inner))
        {
            return inner;
        }

        var leading = inner[..^inner.TrimStart().Length];
        var trailing = inner[inner.TrimEnd().Length..];
        var core = inner.Trim();
        return $"{leading}{marker}{core}{marker}{trailing}";
    }

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptStyleBlockRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreakRegex();

    [GeneratedRegex(@"<ol\b[^>]*>.*?</ol>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex OrderedListBlockRegex();

    [GeneratedRegex(@"<(?:ul|ol)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListContainerOpenRegex();

    [GeneratedRegex(@"<li\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItemOpenRegex();

    [GeneratedRegex(@"</(?:p|div|h[1-6]|blockquote)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex ParagraphCloseRegex();

    [GeneratedRegex(@"</(?:ul|ol|tr)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListOrRowCloseRegex();

    [GeneratedRegex(@"<(?:strong|b)\b[^>]*>(.*?)</(?:strong|b)>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex StrongTagRegex();

    [GeneratedRegex(@"<(?:em|i)\b[^>]*>(.*?)</(?:em|i)>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex EmphasisTagRegex();

    [GeneratedRegex(@"<a\b[^>]*\bhref\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AnchorTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyTagRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MultiNewlineRegex();
}
