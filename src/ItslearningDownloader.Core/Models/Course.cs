namespace ItslearningDownloader.Models;

/// <summary>
/// Represents a course and its associated lectures.
/// </summary>
public sealed record Course(string Title, IReadOnlyList<Lecture> Lectures);
