namespace ItslearningDownloader.Models;

/// <summary>
/// Lightweight summary of a course discovered on itslearning.
/// </summary>
public sealed record CourseSummary(int CourseId, string Title, bool IsStarred);
