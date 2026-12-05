using ItslearningDownloader.Models;

namespace ItslearningDownloader.Fetching;

/// <summary>
/// Abstraction for fetching courses and their lectures from a source.
/// </summary>
public interface ICourseFetcher
{
    /// <summary>
    /// Fetches the available courses and their lectures.
    /// </summary>
    Task<IReadOnlyList<Course>> FetchCoursesAsync(CancellationToken cancellationToken = default);
}
