using ItslearningDownloader.Writing;

namespace ItslearningDownloader.Tests;

public sealed class PathSanitizerTests
{
    [Theory]
    [InlineData("Week 1: Intro / Overview", "Week 1 Intro Overview")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a b c d e f g h i j")]
    [InlineData("Lecture 1... ", "Lecture 1")]
    [InlineData("Course.", "Course")]
    [InlineData("  Multiple   spaces \t and   tabs  ", "Multiple spaces and tabs")]
    public void SanitizeSegment_StripsInvalidCharsAndTrimsTrailingDotsAndSpaces(string input, string expected)
    {
        var actual = PathSanitizer.SanitizeSegment(input);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    [InlineData("???")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData(". . .")]
    public void SanitizeSegment_ReturnsUntitled_WhenResultWouldBeEmptyOrDots(string? input)
    {
        var actual = PathSanitizer.SanitizeSegment(input);

        Assert.Equal("Untitled", actual);
    }

    [Theory]
    [InlineData("Week 1: Slides / Intro.pdf", "Week 1 Slides Intro.pdf")]
    [InlineData("Lecture 1... .pptx", "Lecture 1.pptx")]
    [InlineData("archive.tar.gz", "archive.tar.gz")]
    [InlineData("Dr. Smith: Notes", "Dr. Smith Notes")]
    [InlineData(".pdf", "Untitled.pdf")]
    [InlineData("???.pdf", "Untitled.pdf")]
    [InlineData("", "Untitled")]
    [InlineData("...", "Untitled")]
    [InlineData("???", "Untitled")]
    public void SanitizeFileName_SanitizesStemWhilePreservingValidExtensions(string input, string expected)
    {
        var actual = PathSanitizer.SanitizeFileName(input);

        Assert.Equal(expected, actual);
    }
}
