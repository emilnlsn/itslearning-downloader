using System.Text.Json;
using ItslearningDownloader.Auth;
using ItslearningDownloader.Models;
using ItslearningDownloader.Writing;
using Microsoft.Playwright;

namespace ItslearningDownloader.Fetching;

/// <summary>
/// Fetches courses, lecture plans, and optional lecture attachments from itslearning using a saved Playwright session.
/// </summary>
public sealed class ItslearningCourseFetcher : ICourseFetcher
{
    private const int PageSize = 50;
    private readonly AuthService _authService;
    private readonly bool _includeUnstarred;
    private readonly string? _downloadVaultPath;
    private readonly string? _courseFilter;
    private readonly IProgress<SyncProgress>? _progress;

    /// <summary>
    /// Initializes a new <see cref="ItslearningCourseFetcher"/>.
    /// </summary>
    public ItslearningCourseFetcher(
        AuthService authService,
        bool includeUnstarred = false,
        string? downloadVaultPath = null,
        string? courseFilter = null,
        IProgress<SyncProgress>? progress = null)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _includeUnstarred = includeUnstarred;
        _downloadVaultPath = string.IsNullOrWhiteSpace(downloadVaultPath) ? null : downloadVaultPath;
        _courseFilter = string.IsNullOrWhiteSpace(courseFilter) ? null : courseFilter.Trim();
        _progress = progress;
    }

    /// <summary>
    /// Gets the attachment download summary from the most recent <see cref="FetchCoursesAsync"/> call, if downloads were enabled.
    /// </summary>
    public AttachmentDownloadSummary? LastDownloadSummary { get; private set; }

    /// <summary>
    /// Determines whether an HTTP response payload represents a downloadable file rather than an HTML viewer page.
    /// </summary>
    public static bool IsFilePayload(string? contentType, string? contentDisposition, string fileName)
    {
        if (!string.IsNullOrWhiteSpace(contentDisposition) &&
            contentDisposition.Contains("attachment", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(contentType) &&
            contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            return fileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                   fileName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    /// <summary>
    /// Fetches lightweight summaries of available courses without downloading plans or attachments.
    /// </summary>
    public Task<IReadOnlyList<CourseSummary>> FetchCourseListAsync(
        bool includeUnstarred,
        CancellationToken cancellationToken = default)
    {
        return FetchCourseListAsync(includeUnstarred, _progress, cancellationToken);
    }

    /// <summary>
    /// Fetches lightweight summaries of available courses without downloading plans or attachments.
    /// </summary>
    public async Task<IReadOnlyList<CourseSummary>> FetchCourseListAsync(
        bool includeUnstarred,
        IProgress<SyncProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var effectiveProgress = progress ?? _progress;
        effectiveProgress?.Report(new SyncProgress("Connecting to itslearning to load course list...", Stage: "Courses"));

        using var playwright = await Playwright.CreateAsync();
        var (browser, context) = await OpenOrLoginSessionAsync(playwright, effectiveProgress, cancellationToken);
        await using var _ = browser;
        await using var __ = context;

        var courseCards = await FetchAllCourseCardsAsync(context.APIRequest, includeUnstarred, cancellationToken);

        await context.StorageStateAsync(new BrowserContextStorageStateOptions
        {
            Path = _authService.AuthFilePath
        });

        var summaries = courseCards
            .Select(card => new CourseSummary(
                card.CourseId,
                ItslearningContentMapper.ResolveCourseTitle(card),
                card.IsFavouriteCourse))
            .ToList();

        effectiveProgress?.Report(new SyncProgress($"Loaded {summaries.Count} course(s).", Stage: "Courses"));
        return summaries;
    }

    /// <summary>
    /// Fetches full lecture plans and optional attachments for the specified course IDs.
    /// </summary>
    public async Task<IReadOnlyList<Course>> SyncCoursesAsync(
        IReadOnlyList<int> selectedCourseIds,
        string? downloadVaultPath,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selectedCourseIds);

        LastDownloadSummary = null;
        if (selectedCourseIds.Count == 0)
        {
            return [];
        }

        var effectiveProgress = progress ?? _progress;
        var selectedIdSet = new HashSet<int>(selectedCourseIds);
        var effectiveVaultPath = string.IsNullOrWhiteSpace(downloadVaultPath) ? null : downloadVaultPath;

        using var playwright = await Playwright.CreateAsync();
        var (browser, context) = await OpenOrLoginSessionAsync(playwright, effectiveProgress, cancellationToken);
        await using var _ = browser;
        await using var __ = context;

        effectiveProgress?.Report(new SyncProgress("Fetching course metadata...", Stage: "Courses"));
        var courseCards = await FetchAllCourseCardsAsync(context.APIRequest, includeUnstarred: false, cancellationToken);
        if (selectedIdSet.Any(id => courseCards.All(card => card.CourseId != id)))
        {
            courseCards = await FetchAllCourseCardsAsync(context.APIRequest, includeUnstarred: true, cancellationToken);
        }

        var cardById = courseCards.ToDictionary(card => card.CourseId);
        var orderedCards = new List<CourseCardDto>(selectedCourseIds.Count);
        var seenSelected = new HashSet<int>();
        foreach (var id in selectedCourseIds)
        {
            if (seenSelected.Add(id) && cardById.TryGetValue(id, out var card))
            {
                orderedCards.Add(card);
            }
        }

        return await FetchPlansAndAttachmentsAsync(
            context,
            orderedCards,
            effectiveVaultPath,
            effectiveProgress,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Course>> FetchCoursesAsync(CancellationToken cancellationToken = default)
    {
        LastDownloadSummary = null;

        using var playwright = await Playwright.CreateAsync();
        var (browser, context) = await OpenOrLoginSessionAsync(playwright, _progress, cancellationToken);
        await using var _ = browser;
        await using var __ = context;

        _progress?.Report(new SyncProgress("Fetching course list...", Stage: "Courses"));
        var courseCards = await FetchAllCourseCardsAsync(context.APIRequest, _includeUnstarred, cancellationToken);
        if (_courseFilter is not null)
        {
            courseCards = courseCards
                .Where(card =>
                    (!string.IsNullOrWhiteSpace(card.Title) &&
                     card.Title.Contains(_courseFilter, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(card.FriendlyName) &&
                     card.FriendlyName.Contains(_courseFilter, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        return await FetchPlansAndAttachmentsAsync(
            context,
            courseCards,
            _downloadVaultPath,
            _progress,
            cancellationToken);
    }

    private async Task<IReadOnlyList<Course>> FetchPlansAndAttachmentsAsync(
        IBrowserContext context,
        IReadOnlyList<CourseCardDto> courseCards,
        string? downloadVaultPath,
        IProgress<SyncProgress>? progress,
        CancellationToken cancellationToken)
    {
        var courses = new List<Course>(courseCards.Count);
        var totalCourses = courseCards.Count;

        for (var i = 0; i < totalCourses; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var card = courseCards[i];
            var courseTitle = ItslearningContentMapper.ResolveCourseTitle(card);
            progress?.Report(new SyncProgress(
                $"Fetching lectures for '{courseTitle}' ({i + 1}/{totalCourses})...",
                i + 1,
                totalCourses,
                SyncProgressLevel.Info,
                "Plans"));

            var plans = await FetchAllPlansForCourseAsync(context.APIRequest, card.CourseId, cancellationToken);
            courses.Add(ItslearningContentMapper.MapCourse(card, plans, _authService.ItslearningUrl));
        }

        if (downloadVaultPath is not null)
        {
            var downloadPage = await context.NewPageAsync();
            try
            {
                var targetWriter = new ObsidianWriter(downloadVaultPath);
                LastDownloadSummary = await AttachmentDownloadOrchestrator.DownloadAllAsync(
                    courses,
                    targetWriter,
                    (attachment, tempPath, ct) => DownloadAttachmentAsync(downloadPage, attachment, tempPath, ct),
                    progress,
                    cancellationToken);
            }
            finally
            {
                await downloadPage.CloseAsync();
            }
        }

        await context.StorageStateAsync(new BrowserContextStorageStateOptions
        {
            Path = _authService.AuthFilePath
        });

        return courses;
    }

    private async Task<(IBrowser Browser, IBrowserContext Context)> OpenOrLoginSessionAsync(
        IPlaywright playwright,
        IProgress<SyncProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(_authService.AuthFilePath))
        {
            progress?.Report(new SyncProgress(
                $"No saved session found at '{_authService.AuthFilePath}'. Launching browser for interactive login...",
                Stage: "Auth"));
            await _authService.LoginAsync(progress, cancellationToken);
        }

        var session = await OpenAuthenticatedSessionAsync(playwright, cancellationToken);
        if (session is null)
        {
            progress?.Report(new SyncProgress(
                "Saved session expired or redirected to SSO. Launching browser for interactive login...",
                Stage: "Auth"));
            await _authService.LoginAsync(progress, cancellationToken);

            session = await OpenAuthenticatedSessionAsync(playwright, cancellationToken);
            if (session is null)
            {
                throw new InvalidOperationException("Authentication failed after interactive login; session did not reach the itslearning dashboard.");
            }
        }

        return session.Value;
    }

    private async Task<(IBrowser Browser, IBrowserContext Context)?> OpenAuthenticatedSessionAsync(
        IPlaywright playwright,
        CancellationToken cancellationToken)
    {
        var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true
        });

        try
        {
            var context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                StorageStatePath = _authService.AuthFilePath
            });

            var page = await context.NewPageAsync();
            var courseCardsUrl = new Uri(_authService.ItslearningUrl, "/CourseCards").ToString();

            await page.GotoAsync(courseCardsUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            }).WaitAsync(cancellationToken);

            if (!AuthService.IsDashboardUrl(_authService.ItslearningUrl, page.Url))
            {
                await context.DisposeAsync();
                await browser.DisposeAsync();
                return null;
            }

            await page.CloseAsync();
            return (browser, context);
        }
        catch
        {
            await browser.DisposeAsync();
            throw;
        }
    }

    private async Task<List<CourseCardDto>> FetchAllCourseCardsAsync(
        IAPIRequestContext apiRequest,
        bool includeUnstarred,
        CancellationToken cancellationToken)
    {
        var result = new List<CourseCardDto>();
        var seenIds = new HashSet<int>();

        await CollectCourseCardsAsync(
            apiRequest,
            pageIndex => $"/restapi/personal/courses/cards/starred/v1?SortBy=Rank&isShowMore=false&PageIndex={pageIndex}&PageSize={PageSize}",
            result,
            seenIds,
            cancellationToken);

        if (includeUnstarred || result.Count == 0)
        {
            await CollectCourseCardsAsync(
                apiRequest,
                pageIndex => $"/restapi/personal/courses/cards/unstarred/v1?SortBy=Title&isShowMore=false&PageIndex={pageIndex}&PageSize={PageSize}",
                result,
                seenIds,
                cancellationToken);
        }

        return result;
    }

    private async Task CollectCourseCardsAsync(
        IAPIRequestContext apiRequest,
        Func<int, string> relativeUrlFactory,
        List<CourseCardDto> destination,
        HashSet<int> seenIds,
        CancellationToken cancellationToken)
    {
        var pageIndex = 0;
        var fetchedTotal = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var body = await GetJsonAsync(apiRequest, relativeUrlFactory(pageIndex), cancellationToken);
            var parsed = ItslearningContentMapper.ParseCourseCards(body);
            var items = parsed.EntityArray;
            if (items is null || items.Count == 0)
            {
                break;
            }

            foreach (var card in items)
            {
                if (seenIds.Add(card.CourseId))
                {
                    destination.Add(card);
                }
            }

            fetchedTotal += items.Count;
            if (fetchedTotal >= parsed.Total)
            {
                break;
            }

            pageIndex++;
        }
    }

    private async Task<List<PlanDto>> FetchAllPlansForCourseAsync(
        IAPIRequestContext apiRequest,
        int courseId,
        CancellationToken cancellationToken)
    {
        var plans = new List<PlanDto>();
        var pageIndex = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relativeUrl = $"/restapi/personal/course/{courseId}/plans/all/v1?PageIndex={pageIndex}&PageSize={PageSize}&ChildId=0";
            var body = await GetJsonAsync(apiRequest, relativeUrl, cancellationToken);
            var parsed = ItslearningContentMapper.ParsePlans(body);
            var items = parsed.EntityArray;
            if (items is null || items.Count == 0)
            {
                break;
            }

            plans.AddRange(items);
            if (plans.Count >= parsed.Total)
            {
                break;
            }

            pageIndex++;
        }

        return plans;
    }

    private async Task<string> GetJsonAsync(
        IAPIRequestContext apiRequest,
        string relativeUrl,
        CancellationToken cancellationToken)
    {
        var requestUrl = new Uri(_authService.ItslearningUrl, relativeUrl).ToString();
        var response = await apiRequest.GetAsync(requestUrl).WaitAsync(cancellationToken);
        var body = await response.TextAsync().WaitAsync(cancellationToken);

        if (!response.Ok)
        {
            throw new InvalidOperationException(
                $"itslearning API request '{relativeUrl}' failed with HTTP {response.Status} ({response.StatusText}).");
        }

        var trimmed = body.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('['))
        {
            throw new InvalidOperationException(
                $"itslearning API request '{relativeUrl}' returned non-JSON content (session may have expired).");
        }

        try
        {
            using var _ = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"itslearning API request '{relativeUrl}' returned malformed JSON.", ex);
        }

        return body;
    }

    private async Task DownloadAttachmentAsync(
        IPage page,
        Attachment attachment,
        string tempPath,
        CancellationToken cancellationToken)
    {
        // Tier 1: Try direct APIRequest GET using the authenticated session cookies.
        if (await TrySaveApiResponseAsync(page.Context.APIRequest, attachment.DownloadUrl, attachment.FileName, tempPath, cancellationToken))
        {
            return;
        }

        // Tier 2: Open the viewer page and resolve the DownloadRedirect.ashx link inside the resource iframe.
        await page.GotoAsync(attachment.DownloadUrl, new PageGotoOptions
        {
            WaitUntil = WaitUntilState.DOMContentLoaded
        }).WaitAsync(cancellationToken);

        var extensionDownloadLocator = page
            .FrameLocator("iframe#ctl00_ContentPlaceHolder_ExtensionIframe")
            .Locator("#ctl00_ctl00_MainFormContent_DownloadLinkForViewType, a[href*=\"DownloadRedirect.ashx\"], a[download]")
            .First;

        try
        {
            await extensionDownloadLocator.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Attached,
                Timeout = 12_000
            }).WaitAsync(cancellationToken);

            var href = await extensionDownloadLocator.GetAttributeAsync("href").WaitAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(href))
            {
                var frameBaseUrl = page.Frames
                    .FirstOrDefault(f => f.Url.Contains("resource.itslearning.com", StringComparison.OrdinalIgnoreCase))
                    ?.Url ?? page.Url;

                if (Uri.TryCreate(new Uri(frameBaseUrl), href, out var resolvedUri) &&
                    await TrySaveApiResponseAsync(page.Context.APIRequest, resolvedUri.ToString(), attachment.FileName, tempPath, cancellationToken))
                {
                    return;
                }
            }
        }
        catch (TimeoutException)
        {
            // Fall through to click-based Playwright download fallback.
        }
        catch (PlaywrightException)
        {
            // Fall through to click-based Playwright download fallback.
        }

        // Tier 3: Fall back to clicking a download button/link and waiting for Playwright's download event.
        var clickable = await FindDownloadControlAsync(page, cancellationToken);
        if (clickable is null)
        {
            throw new InvalidOperationException(
                $"Could not locate a downloadable payload or button for '{attachment.FileName}' ({attachment.DownloadUrl}).");
        }

        var download = await page.RunAndWaitForDownloadAsync(
            async () => await clickable.ClickAsync(new LocatorClickOptions { Timeout = 10_000 }),
            new PageRunAndWaitForDownloadOptions { Timeout = 30_000 }).WaitAsync(cancellationToken);

        await download.SaveAsAsync(tempPath).WaitAsync(cancellationToken);
    }

    private static async Task<bool> TrySaveApiResponseAsync(
        IAPIRequestContext apiRequest,
        string url,
        string fileName,
        string tempPath,
        CancellationToken cancellationToken)
    {
        var response = await apiRequest.GetAsync(url).WaitAsync(cancellationToken);
        if (!response.Ok)
        {
            return false;
        }

        var contentType = GetHeaderValue(response.Headers, "content-type");
        var contentDisposition = GetHeaderValue(response.Headers, "content-disposition");
        if (!IsFilePayload(contentType, contentDisposition, fileName))
        {
            return false;
        }

        var bytes = await response.BodyAsync().WaitAsync(cancellationToken);
        await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken);
        return true;
    }

    private static async Task<ILocator?> FindDownloadControlAsync(IPage page, CancellationToken cancellationToken)
    {
        string[] selectors =
        [
            "#ctl00_ctl00_MainFormContent_DownloadLinkForViewType",
            "a[href*=\"DownloadRedirect.ashx\"]",
            "a[download]",
            "#downloadModelButton",
            "button:has-text(\"Download\")",
            "a:has-text(\"Download\")"
        ];

        var orderedFrames = page.Frames
            .OrderByDescending(f =>
                f.Url.Contains("resource.itslearning.com", StringComparison.OrdinalIgnoreCase) ||
                f.Url.Contains("PdfViewer", StringComparison.OrdinalIgnoreCase) ||
                f.Url.Contains("platform.itslearning.com", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var frame in orderedFrames)
        {
            foreach (var selector in selectors)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var locator = frame.Locator(selector).First;
                    if (await locator.CountAsync().WaitAsync(cancellationToken) > 0 &&
                        await locator.IsVisibleAsync().WaitAsync(cancellationToken))
                    {
                        return locator;
                    }
                }
                catch (PlaywrightException)
                {
                    // Frame navigated or detached; continue probing remaining frames/selectors.
                }
            }
        }

        return null;
    }

    private static string? GetHeaderValue(IReadOnlyDictionary<string, string> headers, string name)
    {
        foreach (var pair in headers)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }
}
