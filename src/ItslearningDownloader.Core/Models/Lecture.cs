namespace ItslearningDownloader.Models;

/// <summary>
/// Represents a single lecture within a course.
/// </summary>
public sealed record Lecture(
    string Title,
    DateOnly? Date = null,
    string? Content = null,
    IReadOnlyList<Attachment>? Attachments = null);
