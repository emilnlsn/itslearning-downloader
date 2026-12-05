using ItslearningDownloader.Models;

namespace ItslearningDownloader.Fetching;

/// <summary>
/// Provides mocked course and lecture data for offline development and testing.
/// </summary>
public sealed class MockCourseFetcher : ICourseFetcher
{
    /// <inheritdoc />
    public Task<IReadOnlyList<Course>> FetchCoursesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<Course> courses =
        [
            new Course(
                "DM507: Algorithms & Data Structures",
                [
                    new Lecture("Lecture 01: Asymptotic Complexity & Recurrences", new DateOnly(2026, 9, 1)),
                    new Lecture("Lecture 02: Divide and Conquer / Master Theorem", new DateOnly(2026, 9, 4)),
                    new Lecture("Lecture 03: Heaps, Quicksort & Order Statistics", new DateOnly(2026, 9, 8))
                ]),
            new Course(
                "DM552: Programming Languages",
                [
                    new Lecture("Week 1: Syntax, BNF & Abstract Syntax Trees", new DateOnly(2026, 9, 2)),
                    new Lecture("Week 2: Type Systems | Polymorphism & Inference", new DateOnly(2026, 9, 9))
                ]),
            new Course(
                "AI501: Machine Learning Foundations",
                [
                    new Lecture("Intro: What is Statistical Learning?", new DateOnly(2026, 9, 3)),
                    new Lecture("Linear Models & Gradient Descent...", null)
                ])
        ];

        return Task.FromResult(courses);
    }
}
