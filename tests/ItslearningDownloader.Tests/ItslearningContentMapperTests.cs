using ItslearningDownloader.Fetching;

namespace ItslearningDownloader.Tests;

public sealed class ItslearningContentMapperTests
{
    private static readonly Uri BaseUrl = new("https://sdu.itslearning.com");

    [Fact]
    public void ParseCourseCards_ParsesPascalCaseJson()
    {
        const string json = """
            {
              "EntityArray": [
                {
                  "CourseId": 50352,
                  "Title": "Operating systems and distributed systems, (E26)",
                  "FriendlyName": null,
                  "IsFavouriteCourse": true
                }
              ],
              "Total": 1
            }
            """;

        var parsed = ItslearningContentMapper.ParseCourseCards(json);

        Assert.Equal(1, parsed.Total);
        Assert.NotNull(parsed.EntityArray);
        var card = Assert.Single(parsed.EntityArray);
        Assert.Equal(50352, card.CourseId);
        Assert.Equal("Operating systems and distributed systems, (E26)", card.Title);
        Assert.True(card.IsFavouriteCourse);
    }

    [Fact]
    public void ParsePlans_ParsesCamelCaseJsonWithStringOrObjectTopic()
    {
        const string json = """
            {
              "entityArray": [
                {
                  "id": 409125,
                  "title": "Lecture",
                  "description": "Lecture Slides",
                  "displayDescription": "Lecture Slides",
                  "start": "2026-09-03T12:00:00+00:00",
                  "stop": "2026-09-03T14:00:00+00:00",
                  "topic": "01: Introduction",
                  "elements": [
                    {
                      "id": 2444874,
                      "title": "OSDS Intro.pdf",
                      "typeName": "File",
                      "planPageUrl": "/plans/courses/50352/plan/409125/element/2444874",
                      "url": "/LearningToolElement/ViewLearningToolElement.aspx?LearningToolElementId=2444874"
                    }
                  ]
                },
                {
                  "id": 409126,
                  "title": "Exercise",
                  "description": "",
                  "displayDescription": "",
                  "start": null,
                  "stop": null,
                  "topic": { "name": "02: Processes" },
                  "elements": []
                }
              ],
              "total": 2
            }
            """;

        var parsed = ItslearningContentMapper.ParsePlans(json);

        Assert.Equal(2, parsed.Total);
        Assert.NotNull(parsed.EntityArray);
        Assert.Equal(2, parsed.EntityArray.Count);
        Assert.Equal("01: Introduction", ItslearningContentMapper.ExtractTopicName(parsed.EntityArray[0].Topic));
        Assert.Equal("02: Processes", ItslearningContentMapper.ExtractTopicName(parsed.EntityArray[1].Topic));
    }

    [Theory]
    [InlineData("Lecture", "01: Introduction", "01: Introduction - Lecture")]
    [InlineData("General Course Information", "General Course Information", "General Course Information")]
    [InlineData("01: Introduction: Overview", "01: Introduction", "01: Introduction: Overview")]
    [InlineData("Lecture 1: Basics", null, "Lecture 1: Basics")]
    [InlineData("", "03: Concurrency", "03: Concurrency")]
    [InlineData("   ", null, "Untitled Lecture")]
    public void FormatLectureTitle_CombinesAndDeduplicatesTopicAndPlanTitle(
        string? planTitle,
        string? topicName,
        string expected)
    {
        var actual = ItslearningContentMapper.FormatLectureTitle(planTitle, topicName);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void HtmlToMarkdown_ConvertsBlocksFormattingAndEntities()
    {
        const string html =
            "<p><strong>This lecture </strong>covers <em>basic</em> rules &amp; syntax.&nbsp;<br />Next line:</p>" +
            "<ul><li>Item one</li><li>Item two</li></ul>";

        var markdown = ItslearningContentMapper.HtmlToMarkdown(html);

        const string expected =
            "**This lecture** covers *basic* rules & syntax.\nNext line:\n\n- Item one\n- Item two";
        Assert.Equal(expected, markdown);
    }

    [Fact]
    public void BuildLectureContent_AndExtractAttachments_SeparateFilesFromLinksAndActivities()
    {
        var planWithContent = new PlanDto(
            Id: 412637,
            Title: "Lecture 2",
            Description: "<p>Intro text</p>",
            DisplayDescription: "<p><strong>Key</strong> concepts</p>",
            Start: "2026-09-08T14:00:00+00:00",
            Stop: null,
            Topic: null,
            Elements:
            [
                new PlanElementDto(1, "Slides: Intro.pdf", "File", "/plans/courses/50103/plan/412637/element/1", "/LearningToolElement/ViewLearningToolElement.aspx?LearningToolElementId=1", 5009),
                new PlanElementDto(2, "Slides: Intro.pdf", "File", "/plans/courses/50103/plan/412637/element/2", "/LearningToolElement/ViewLearningToolElement.aspx?LearningToolElementId=2", 5009),
                new PlanElementDto(3, "Video", "Link", null, "https://example.com/video"),
                new PlanElementDto(4, "Guide", "Page", "/plans/courses/50103/plan/412637/element/4", "/page/4")
            ]);

        var content = ItslearningContentMapper.BuildLectureContent(planWithContent, BaseUrl);
        var attachments = ItslearningContentMapper.ExtractAttachments(planWithContent, BaseUrl);

        Assert.NotNull(content);
        Assert.Contains("**Key** concepts", content);
        Assert.Contains("## Links & Activities", content);
        Assert.DoesNotContain("## Resources", content);
        Assert.DoesNotContain("Slides: Intro.pdf", content);
        Assert.Contains("- **Link:** [Video](https://example.com/video)", content);
        Assert.Contains("- **Page:** [Guide](https://sdu.itslearning.com/plans/courses/50103/plan/412637/element/4)", content);

        Assert.Equal(2, attachments.Count);
        Assert.Equal("Slides Intro.pdf", attachments[0].FileName);
        Assert.Equal("https://sdu.itslearning.com/LearningToolElement/ViewLearningToolElement.aspx?LearningToolElementId=1", attachments[0].DownloadUrl);
        Assert.Equal("Slides Intro (2).pdf", attachments[1].FileName);
        Assert.Equal("https://sdu.itslearning.com/LearningToolElement/ViewLearningToolElement.aspx?LearningToolElementId=2", attachments[1].DownloadUrl);

        var emptyPlan = new PlanDto(99, "Empty", "", "   ", null, null, null, []);
        Assert.Null(ItslearningContentMapper.BuildLectureContent(emptyPlan, BaseUrl));
        Assert.Empty(ItslearningContentMapper.ExtractAttachments(emptyPlan, BaseUrl));
    }

    [Fact]
    public void MapCourse_DisambiguatesDuplicateLectureTitles_AndParsesDates()
    {
        var card = new CourseCardDto(50352, "Operating systems, (E26)", null, true);
        var plans = new[]
        {
            new PlanDto(1, "Lecture", "First", null, "2026-09-03T12:00:00+00:00", null, null, []),
            new PlanDto(2, "Lecture", "Second", null, "2026-09-10T12:00:00+00:00", null, null, []),
            new PlanDto(3, "Lecture", "Third same day", null, "2026-09-10T14:00:00+00:00", null, null, []),
            new PlanDto(4, "Lecture", "Fourth undated", null, null, null, null, [])
        };

        var course = ItslearningContentMapper.MapCourse(card, plans, BaseUrl);

        Assert.Equal("Operating systems, (E26)", course.Title);
        Assert.Equal(4, course.Lectures.Count);
        Assert.Equal("Lecture", course.Lectures[0].Title);
        Assert.Equal(new DateOnly(2026, 9, 3), course.Lectures[0].Date);
        Assert.Equal("Lecture (2026-09-10)", course.Lectures[1].Title);
        Assert.Equal("Lecture (2026-09-10) (2)", course.Lectures[2].Title);
        Assert.Equal("Lecture (2)", course.Lectures[3].Title);
        Assert.Null(course.Lectures[3].Date);
    }

    [Fact]
    public void HtmlToMarkdown_PreservesSafeLinks_StripsScripts_SeparatesParagraphs_AndNumbersOrderedLists()
    {
        const string html =
            "<script>alert('xss')</script><style>.x{color:red}</style>" +
            "<p>First paragraph.</p>" +
            "<p>See <a href=\"https://example.com/docs?a=1&amp;b=2\">the docs</a> and <a href=\"javascript:alert(1)\">unsafe</a>.</p>" +
            "<ol><li>Step one</li><li>Step two</li></ol>";

        var markdown = ItslearningContentMapper.HtmlToMarkdown(html);

        const string expected =
            "First paragraph.\n\n" +
            "See [the docs](https://example.com/docs?a=1&b=2) and unsafe.\n\n" +
            "1. Step one\n2. Step two";
        Assert.Equal(expected, markdown);
    }

    [Fact]
    public void BuildLectureContent_EscapesSpacesAndParenthesesInUrls()
    {
        var plan = new PlanDto(
            1,
            "Lecture",
            null,
            null,
            null,
            null,
            null,
            [new PlanElementDto(10, "Paper (2026)", "Link", "https://example.com/my file (1).pdf", null)]);

        var content = ItslearningContentMapper.BuildLectureContent(plan, BaseUrl);

        Assert.NotNull(content);
        Assert.Contains("[Paper (2026)](https://example.com/my%20file%20%281%29.pdf)", content);
    }

    [Fact]
    public void ParsePlanDate_ConvertsUtcTimestampsToTargetTimeZone()
    {
        var plusTwo = TimeZoneInfo.CreateCustomTimeZone("TestPlus2", TimeSpan.FromHours(2), "UTC+2", "UTC+2");

        var date = ItslearningContentMapper.ParsePlanDate("2026-09-02T23:00:00Z", plusTwo);

        Assert.Equal(new DateOnly(2026, 9, 3), date);
    }

    [Fact]
    public void EnsureUniqueCourseTitle_DisambiguatesSanitizedCollisions()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var first = ItslearningContentMapper.EnsureUniqueCourseTitle("Algorithms: Fall", 101, seen);
        var second = ItslearningContentMapper.EnsureUniqueCourseTitle("Algorithms / Fall", 202, seen);

        Assert.Equal("Algorithms: Fall", first);
        Assert.Equal("Algorithms / Fall (202)", second);
    }
}
