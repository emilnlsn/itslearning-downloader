using System.Net;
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
    private const int MaxPagesPerEndpoint = 500;
    private const int DownloadBufferSize = 81920;

    private readonly AuthService _authService;
    private readonly bool _includeUnstarred;
    private readonly string? _downloadVaultPath;
    private readonly string? _courseFilter;
    private readonly IProgress<SyncProgress>? _progress;
    private readonly Action<Course>? _onCourseCompleted;

    /// <summary>
    /// Initializes a new <see cref="ItslearningCourseFetcher"/>.
    /// </summary>
    public ItslearningCourseFetcher(
        AuthService authService,
        bool includeUnstarred = false,
        string? downloadVaultPath = null,
        string? courseFilter = null,
        IProgress<SyncProgress>? progress = null,
        Action<Course>? onCourseCompleted = null)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _includeUnstarred = includeUnstarred;
        _downloadVaultPath = string.IsNullOrWhiteSpace(downloadVaultPath) ? null : downloadVaultPath;
        _courseFilter = string.IsNullOrWhiteSpace(courseFilter) ? null : courseFilter.Trim();
        _progress = progress;
        _onCourseCompleted = onCourseCompleted;
    }

    /// <summary>
    /// Gets the attachment download summary from the most recent <see cref="FetchCoursesAsync"/> or <see cref="SyncCoursesAsync"/> call, if downloads were enabled.
    /// </summary>
    public AttachmentDownloadSummary? LastDownloadSummary { get; private set; }

    /// <summary>
    /// Determines whether an HTTP response payload represents a downloadable file rather than an HTML viewer or API error page.
    /// </summary>
    public static bool IsFilePayload(string? contentType, string? contentDisposition, string fileName)
    {
        if (HasAttachmentDisposition(contentDisposition))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(contentType))
        {
            if (contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase) ||
                contentType.Contains("application/xhtml+xml", StringComparison.OrdinalIgnoreCase))
            {
                return fileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                       fileName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) ||
                       fileName.EndsWith(".xhtml", StringComparison.OrdinalIgnoreCase);
            }

            if (contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
            {
                return fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
            }
        }

        return true;
    }

    /// <summary>
    /// Determines whether a URL points to an itslearning viewer wrapper page rather than a direct file endpoint.
    /// </summary>
    public static bool IsViewerWrapperUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        return url.Contains("ViewLearningToolElement.aspx", StringComparison.OrdinalIgnoreCase) ||
               (url.Contains("/plans/courses/", StringComparison.OrdinalIgnoreCase) &&
                url.Contains("/element/", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Builds a tokenized WOPI <c>/contents</c> download URL from an Office Online form action URL and access token.
    /// </summary>
    public static string? TryBuildWopiContentsUrl(string? formActionUrl, string? accessToken) =>
        TryBuildWopiUrl(formActionUrl, accessToken, appendContents: true);

    /// <summary>
    /// Builds a tokenized WOPI <c>CheckFileInfo</c> URL from an Office Online form action URL and access token.
    /// </summary>
    public static string? TryBuildWopiCheckFileInfoUrl(string? formActionUrl, string? accessToken) =>
        TryBuildWopiUrl(formActionUrl, accessToken, appendContents: false);

    /// <summary>
    /// Extracts a valid HTTP(S) <c>DownloadUrl</c> property from a WOPI <c>CheckFileInfo</c> JSON payload.
    /// </summary>
    public static string? TryExtractWopiDownloadUrl(string? checkFileInfoJson)
    {
        if (string.IsNullOrWhiteSpace(checkFileInfoJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(checkFileInfoJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, "DownloadUrl", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var rawUrl = property.Value.GetString()?.Trim();
                return !string.IsNullOrWhiteSpace(rawUrl) &&
                       Uri.TryCreate(rawUrl, UriKind.Absolute, out var downloadUri) &&
                       IsSafeWopiUri(downloadUri)
                    ? rawUrl
                    : null;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private static string? TryBuildWopiUrl(string? formActionUrl, string? accessToken, bool appendContents)
    {
        if (string.IsNullOrWhiteSpace(formActionUrl) || string.IsNullOrWhiteSpace(accessToken))
        {
            return null;
        }

        if (!Uri.TryCreate(formActionUrl.Trim(), UriKind.Absolute, out var actionUri) || !IsHttpUri(actionUri))
        {
            return null;
        }

        var wopiSrc = TryExtractWopiSrcParameter(actionUri);
        if (string.IsNullOrWhiteSpace(wopiSrc) ||
            !Uri.TryCreate(wopiSrc.Trim(), UriKind.Absolute, out var wopiUri) ||
            !IsSafeWopiUri(wopiUri))
        {
            return null;
        }

        var builder = new UriBuilder(wopiUri) { Fragment = string.Empty };
        if (appendContents)
        {
            var trimmedPath = builder.Path.TrimEnd('/');
            builder.Path = trimmedPath.EndsWith("/contents", StringComparison.OrdinalIgnoreCase)
                ? trimmedPath
                : $"{trimmedPath}/contents";
        }

        var escapedToken = Uri.EscapeDataString(accessToken.Trim());
        var existingQuery = builder.Query.TrimStart('?');
        builder.Query = string.IsNullOrEmpty(existingQuery)
            ? $"access_token={escapedToken}"
            : $"{existingQuery}&access_token={escapedToken}";

        return builder.Uri.AbsoluteUri;
    }

    private static string? TryExtractWopiSrcParameter(Uri actionUri)
    {
        var query = actionUri.Query.TrimStart('?');
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        foreach (var segment in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eqIndex = segment.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            try
            {
                var key = Uri.UnescapeDataString(segment[..eqIndex]);
                if (string.Equals(key, "WOPISrc", StringComparison.OrdinalIgnoreCase))
                {
                    return Uri.UnescapeDataString(segment[(eqIndex + 1)..]);
                }
            }
            catch (UriFormatException)
            {
                return null;
            }
        }

        return null;
    }

    private static bool IsHttpUri(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static bool IsSafeWopiUri(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
        (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback);

    private bool IsAllowedWopiHost(Uri uri) =>
        uri.IsLoopback ||
        string.Equals(uri.Host, _authService.ItslearningUrl.Host, StringComparison.OrdinalIgnoreCase) ||
        uri.Host.EndsWith(".itslearning.com", StringComparison.OrdinalIgnoreCase);

    private static bool HasAttachmentDisposition(string? contentDisposition) =>
        !string.IsNullOrWhiteSpace(contentDisposition) &&
        contentDisposition.Contains("attachment", StringComparison.OrdinalIgnoreCase);

    private static bool IsHtmlContentType(string? contentType) =>
        !string.IsNullOrWhiteSpace(contentType) &&
        (contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase) ||
         contentType.Contains("application/xhtml+xml", StringComparison.OrdinalIgnoreCase));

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

        using var playwright = await AuthService.WaitObservedAsync(Playwright.CreateAsync(), cancellationToken)
            .ConfigureAwait(false);
        var (browser, context) = await OpenOrLoginSessionAsync(playwright, effectiveProgress, cancellationToken)
            .ConfigureAwait(false);
        await using var _ = browser;
        await using var __ = context;

        var courseCards = await FetchAllCourseCardsAsync(context.APIRequest, includeUnstarred, cancellationToken)
            .ConfigureAwait(false);

        await AuthService.SaveStorageStateAtomicallyAsync(context, _authService.AuthFilePath, cancellationToken)
            .ConfigureAwait(false);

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
        CancellationToken cancellationToken = default,
        Action<Course>? onCourseCompleted = null)
    {
        ArgumentNullException.ThrowIfNull(selectedCourseIds);

        LastDownloadSummary = null;
        if (selectedCourseIds.Count == 0)
        {
            return [];
        }

        var effectiveProgress = progress ?? _progress;
        var effectiveCourseCompleted = onCourseCompleted ?? _onCourseCompleted;
        var selectedIdSet = new HashSet<int>(selectedCourseIds);
        var effectiveVaultPath = string.IsNullOrWhiteSpace(downloadVaultPath) ? null : downloadVaultPath;

        using var playwright = await AuthService.WaitObservedAsync(Playwright.CreateAsync(), cancellationToken)
            .ConfigureAwait(false);
        var (browser, context) = await OpenOrLoginSessionAsync(playwright, effectiveProgress, cancellationToken)
            .ConfigureAwait(false);
        await using var _ = browser;
        await using var __ = context;

        effectiveProgress?.Report(new SyncProgress("Fetching course metadata...", Stage: "Courses"));

        var courseCards = new List<CourseCardDto>();
        var seenIds = new HashSet<int>();
        await CollectCourseCardsAsync(
            context.APIRequest,
            pageIndex => $"/restapi/personal/courses/cards/starred/v1?SortBy=Rank&isShowMore=false&PageIndex={pageIndex}&PageSize={PageSize}",
            courseCards,
            seenIds,
            cancellationToken).ConfigureAwait(false);

        if (selectedIdSet.Any(id => !seenIds.Contains(id)))
        {
            await CollectCourseCardsAsync(
                context.APIRequest,
                pageIndex => $"/restapi/personal/courses/cards/unstarred/v1?SortBy=Title&isShowMore=false&PageIndex={pageIndex}&PageSize={PageSize}",
                courseCards,
                seenIds,
                cancellationToken).ConfigureAwait(false);
        }

        var cardById = courseCards.ToDictionary(card => card.CourseId);
        var orderedCards = new List<CourseCardDto>(selectedCourseIds.Count);
        var seenSelected = new HashSet<int>();
        foreach (var id in selectedCourseIds)
        {
            if (!seenSelected.Add(id))
            {
                continue;
            }

            if (cardById.TryGetValue(id, out var card))
            {
                orderedCards.Add(card);
            }
            else
            {
                effectiveProgress?.Report(new SyncProgress(
                    $"Warning: Selected course ID {id} was not returned by itslearning.",
                    Level: SyncProgressLevel.Warning,
                    Stage: "Courses"));
            }
        }

        return await FetchPlansAndAttachmentsAsync(
            context,
            orderedCards,
            effectiveVaultPath,
            effectiveProgress,
            effectiveCourseCompleted,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Course>> FetchCoursesAsync(CancellationToken cancellationToken = default)
    {
        LastDownloadSummary = null;

        using var playwright = await AuthService.WaitObservedAsync(Playwright.CreateAsync(), cancellationToken)
            .ConfigureAwait(false);
        var (browser, context) = await OpenOrLoginSessionAsync(playwright, _progress, cancellationToken)
            .ConfigureAwait(false);
        await using var _ = browser;
        await using var __ = context;

        _progress?.Report(new SyncProgress("Fetching course list...", Stage: "Courses"));
        var courseCards = await FetchAllCourseCardsAsync(context.APIRequest, _includeUnstarred, cancellationToken)
            .ConfigureAwait(false);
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
            _onCourseCompleted,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Course>> FetchPlansAndAttachmentsAsync(
        IBrowserContext context,
        IReadOnlyList<CourseCardDto> courseCards,
        string? downloadVaultPath,
        IProgress<SyncProgress>? progress,
        Action<Course>? onCourseCompleted,
        CancellationToken cancellationToken)
    {
        var courses = new List<Course>(courseCards.Count);
        var seenSanitizedCourseTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var totalCourses = courseCards.Count;
        var plansProgressTotal = downloadVaultPath is not null ? Math.Max(1, totalCourses * 4) : Math.Max(1, totalCourses);
        Exception? lastCourseError = null;

        for (var i = 0; i < totalCourses; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var card = courseCards[i];
            var baseCourseTitle = ItslearningContentMapper.ResolveCourseTitle(card);
            var uniqueCourseTitle = ItslearningContentMapper.EnsureUniqueCourseTitle(
                baseCourseTitle,
                card.CourseId,
                seenSanitizedCourseTitles);

            progress?.Report(new SyncProgress(
                $"Fetching lectures for '{uniqueCourseTitle}' ({i + 1}/{totalCourses})...",
                i + 1,
                plansProgressTotal,
                SyncProgressLevel.Info,
                "Plans"));

            try
            {
                var plans = await FetchAllPlansForCourseAsync(context.APIRequest, card.CourseId, cancellationToken)
                    .ConfigureAwait(false);
                var mapped = ItslearningContentMapper.MapCourse(
                    card,
                    plans,
                    _authService.ItslearningUrl,
                    uniqueCourseTitle);
                courses.Add(mapped);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && totalCourses > 1)
            {
                lastCourseError = ex;
                progress?.Report(new SyncProgress(
                    $"Failed to fetch plans for '{uniqueCourseTitle}': {ex.Message}",
                    i + 1,
                    plansProgressTotal,
                    SyncProgressLevel.Error,
                    "Plans"));
            }
        }

        if (courses.Count == 0 && lastCourseError is not null)
        {
            throw new InvalidOperationException(
                $"Failed to fetch plans for all selected courses: {lastCourseError.Message}",
                lastCourseError);
        }

        if (downloadVaultPath is not null)
        {
            var totalAttachments = courses.Sum(c => c.Lectures.Sum(l => l.Attachments?.Count ?? 0));
            var downloaded = new List<string>();
            var skipped = new List<string>();
            var failed = new List<string>();
            var failureDetails = new List<FailedAttachment>();

            var targetWriter = new ObsidianWriter(downloadVaultPath);
            using var httpClient = await CreateAuthenticatedHttpClientAsync(context, cancellationToken)
                .ConfigureAwait(false);
            var downloadPage = await CreateDownloadPageAsync(context, cancellationToken).ConfigureAwait(false);
            var processedAttachments = 0;

            try
            {
                for (var courseIndex = 0; courseIndex < courses.Count; courseIndex++)
                {
                    var course = courses[courseIndex];
                    var renamedAttachments = new Dictionary<Attachment, string>();

                    var courseSummary = await AttachmentDownloadOrchestrator.DownloadAllAsync(
                        [course],
                        targetWriter,
                        async (attachment, tempPath, ct) =>
                        {
                            try
                            {
                                return await DownloadAttachmentAsync(
                                    downloadPage,
                                    httpClient,
                                    attachment,
                                    tempPath,
                                    ct).ConfigureAwait(false);
                            }
                            catch (PlaywrightException)
                            {
                                downloadPage = await RecreateDownloadPageAsync(context, downloadPage, ct)
                                    .ConfigureAwait(false);
                                throw;
                            }
                        },
                        progress,
                        cancellationToken,
                        onFileNameResolved: (_, _, attachment, resolvedName) =>
                        {
                            renamedAttachments[attachment] = resolvedName;
                        },
                        progressMapper: (cur, _) =>
                        {
                            if (totalAttachments <= 0)
                            {
                                return (950, 1000);
                            }

                            var globalCurrent = processedAttachments + cur;
                            var mapped = 250 + (int)Math.Round(700.0 * globalCurrent / totalAttachments);
                            return (Math.Clamp(mapped, 250, 950), 1000);
                        }).ConfigureAwait(false);

                    processedAttachments += course.Lectures.Sum(l => l.Attachments?.Count ?? 0);
                    downloaded.AddRange(courseSummary.DownloadedFiles);
                    skipped.AddRange(courseSummary.SkippedFiles);
                    failed.AddRange(courseSummary.FailedFiles);
                    failureDetails.AddRange(courseSummary.Failures);

                    if (renamedAttachments.Count > 0)
                    {
                        course = ApplyRenamedAttachments(course, renamedAttachments);
                        courses[courseIndex] = course;
                    }

                    onCourseCompleted?.Invoke(course);
                }
            }
            finally
            {
                try
                {
                    await downloadPage.CloseAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Best-effort page cleanup.
                }
            }

            LastDownloadSummary = new AttachmentDownloadSummary(downloaded, skipped, failed, failureDetails);
        }
        else if (onCourseCompleted is not null)
        {
            foreach (var course in courses)
            {
                cancellationToken.ThrowIfCancellationRequested();
                onCourseCompleted(course);
            }
        }

        await AuthService.SaveStorageStateAtomicallyAsync(context, _authService.AuthFilePath, cancellationToken)
            .ConfigureAwait(false);

        return courses;
    }

    private static Course ApplyRenamedAttachments(Course course, Dictionary<Attachment, string> renamedAttachments)
    {
        var updatedLectures = new List<Lecture>(course.Lectures.Count);
        foreach (var lecture in course.Lectures)
        {
            if (lecture.Attachments is null || lecture.Attachments.Count == 0)
            {
                updatedLectures.Add(lecture);
                continue;
            }

            var updatedAttachments = lecture.Attachments
                .Select(att => renamedAttachments.TryGetValue(att, out var resolvedName)
                    ? att with { FileName = resolvedName }
                    : att)
                .ToList();

            updatedLectures.Add(lecture with { Attachments = updatedAttachments });
        }

        return course with { Lectures = updatedLectures };
    }

    private async Task<HttpClient> CreateAuthenticatedHttpClientAsync(
        IBrowserContext context,
        CancellationToken cancellationToken)
    {
        var cookieContainer = new CookieContainer();
        var cookies = await AuthService.WaitObservedAsync(context.CookiesAsync(), cancellationToken)
            .ConfigureAwait(false);

        foreach (var c in cookies)
        {
            if (string.IsNullOrWhiteSpace(c.Name) || string.IsNullOrWhiteSpace(c.Domain))
            {
                continue;
            }

            try
            {
                var cookie = new System.Net.Cookie(
                    c.Name,
                    c.Value ?? string.Empty,
                    string.IsNullOrWhiteSpace(c.Path) ? "/" : c.Path,
                    c.Domain)
                {
                    Secure = c.Secure,
                    HttpOnly = c.HttpOnly
                };
                cookieContainer.Add(cookie);
            }
            catch (CookieException)
            {
                // Skip cookies whose formatting is rejected by CookieContainer.
            }
        }

        var handler = new SocketsHttpHandler
        {
            CookieContainer = cookieContainer,
            UseCookies = true,
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
    }

    private static async Task<IPage> CreateDownloadPageAsync(IBrowserContext context, CancellationToken cancellationToken)
    {
        var page = await AuthService.WaitObservedAsync(context.NewPageAsync(), cancellationToken)
            .ConfigureAwait(false);
        page.Dialog += (_, dialog) => _ = dialog.DismissAsync();
        return page;
    }

    private static async Task<IPage> RecreateDownloadPageAsync(
        IBrowserContext context,
        IPage stalePage,
        CancellationToken cancellationToken)
    {
        try
        {
            await stalePage.CloseAsync().ConfigureAwait(false);
        }
        catch
        {
            // Ignore errors closing a broken page.
        }

        return await CreateDownloadPageAsync(context, cancellationToken).ConfigureAwait(false);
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
            await _authService.LoginAsync(playwright, progress, cancellationToken).ConfigureAwait(false);
        }
        else if (!AuthService.IsValidStorageStateFile(_authService.AuthFilePath))
        {
            progress?.Report(new SyncProgress(
                $"Saved session at '{_authService.AuthFilePath}' is empty or corrupted. Launching browser for interactive login...",
                Level: SyncProgressLevel.Warning,
                Stage: "Auth"));
            await _authService.LoginAsync(playwright, progress, cancellationToken).ConfigureAwait(false);
        }

        var session = await OpenAuthenticatedSessionAsync(playwright, cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            progress?.Report(new SyncProgress(
                "Saved session expired or redirected to SSO. Launching browser for interactive login...",
                Stage: "Auth"));
            await _authService.LoginAsync(playwright, progress, cancellationToken).ConfigureAwait(false);

            session = await OpenAuthenticatedSessionAsync(playwright, cancellationToken).ConfigureAwait(false);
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
        var browser = await AuthService.WaitObservedAsync(
            playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true }),
            cancellationToken).ConfigureAwait(false);

        IBrowserContext? context = null;
        try
        {
            try
            {
                context = await AuthService.WaitObservedAsync(
                    browser.NewContextAsync(new BrowserNewContextOptions
                    {
                        StorageStatePath = _authService.AuthFilePath
                    }),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is PlaywrightException or JsonException)
            {
                await browser.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            var page = await AuthService.WaitObservedAsync(context.NewPageAsync(), cancellationToken)
                .ConfigureAwait(false);
            var courseCardsUrl = new Uri(_authService.ItslearningUrl, "/CourseCards").ToString();

            await AuthService.WaitObservedAsync(
                page.GotoAsync(courseCardsUrl, new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.Load
                }),
                cancellationToken).ConfigureAwait(false);

            if (!AuthService.IsDashboardUrl(_authService.ItslearningUrl, page.Url))
            {
                await context.DisposeAsync().ConfigureAwait(false);
                await browser.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            if (!await ProbeAuthenticatedApiAsync(context.APIRequest, cancellationToken).ConfigureAwait(false))
            {
                await context.DisposeAsync().ConfigureAwait(false);
                await browser.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            await page.CloseAsync().ConfigureAwait(false);
            return (browser, context);
        }
        catch
        {
            if (context is not null)
            {
                await context.DisposeAsync().ConfigureAwait(false);
            }

            await browser.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<bool> ProbeAuthenticatedApiAsync(
        IAPIRequestContext apiRequest,
        CancellationToken cancellationToken)
    {
        var probeUrl = new Uri(
            _authService.ItslearningUrl,
            "/restapi/personal/courses/cards/starred/v1?SortBy=Rank&isShowMore=false&PageIndex=0&PageSize=1").ToString();

        var response = await AuthService.WaitObservedAsync(apiRequest.GetAsync(probeUrl), cancellationToken)
            .ConfigureAwait(false);
        try
        {
            if (!response.Ok)
            {
                return false;
            }

            var body = await AuthService.WaitObservedAsync(response.TextAsync(), cancellationToken)
                .ConfigureAwait(false);
            var trimmed = body.TrimStart();
            if (!trimmed.StartsWith('{') && !trimmed.StartsWith('['))
            {
                return false;
            }

            try
            {
                using var _ = JsonDocument.Parse(body);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }
        finally
        {
            await response.DisposeAsync().ConfigureAwait(false);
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
            cancellationToken).ConfigureAwait(false);

        if (includeUnstarred || result.Count == 0)
        {
            await CollectCourseCardsAsync(
                apiRequest,
                pageIndex => $"/restapi/personal/courses/cards/unstarred/v1?SortBy=Title&isShowMore=false&PageIndex={pageIndex}&PageSize={PageSize}",
                result,
                seenIds,
                cancellationToken).ConfigureAwait(false);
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

        while (pageIndex < MaxPagesPerEndpoint)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var body = await GetJsonAsync(apiRequest, relativeUrlFactory(pageIndex), cancellationToken)
                .ConfigureAwait(false);
            var parsed = ItslearningContentMapper.ParseCourseCards(body);
            var items = parsed.EntityArray;
            if (items is null || items.Count == 0)
            {
                break;
            }

            var addedThisPage = 0;
            foreach (var card in items)
            {
                if (seenIds.Add(card.CourseId))
                {
                    destination.Add(card);
                    addedThisPage++;
                }
            }

            fetchedTotal += items.Count;
            if (addedThisPage == 0 || items.Count < PageSize || fetchedTotal >= parsed.Total)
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
        var seenPlanIds = new HashSet<int>();
        var pageIndex = 0;
        var fetchedTotal = 0;

        while (pageIndex < MaxPagesPerEndpoint)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relativeUrl = $"/restapi/personal/course/{courseId}/plans/all/v1?PageIndex={pageIndex}&PageSize={PageSize}&ChildId=0";
            var body = await GetJsonAsync(apiRequest, relativeUrl, cancellationToken).ConfigureAwait(false);
            var parsed = ItslearningContentMapper.ParsePlans(body);
            var items = parsed.EntityArray;
            if (items is null || items.Count == 0)
            {
                break;
            }

            var addedThisPage = 0;
            foreach (var plan in items)
            {
                if (seenPlanIds.Add(plan.Id))
                {
                    plans.Add(plan);
                    addedThisPage++;
                }
            }

            fetchedTotal += items.Count;
            if (addedThisPage == 0 || items.Count < PageSize || fetchedTotal >= parsed.Total)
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
        var response = await AuthService.WaitObservedAsync(apiRequest.GetAsync(requestUrl), cancellationToken)
            .ConfigureAwait(false);
        try
        {
            var body = await AuthService.WaitObservedAsync(response.TextAsync(), cancellationToken)
                .ConfigureAwait(false);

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
        finally
        {
            await response.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<string?> DownloadAttachmentAsync(
        IPage page,
        HttpClient httpClient,
        Attachment attachment,
        string tempPath,
        CancellationToken cancellationToken)
    {
        // Tier 1: Try direct streaming HTTP GET using authenticated session cookies.
        var (tier1Saved, tier1Suggested) = await TryDownloadViaHttpStreamAsync(
            httpClient,
            attachment.DownloadUrl,
            attachment.FileName,
            tempPath,
            cancellationToken).ConfigureAwait(false);
        if (tier1Saved)
        {
            return tier1Suggested;
        }

        // Tier 2: Open the viewer page and resolve either the DownloadRedirect.ashx link or a WOPI Office Online form inside the resource iframe.
        await AuthService.WaitObservedAsync(
            page.GotoAsync(attachment.DownloadUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            }),
            cancellationToken).ConfigureAwait(false);

        const string directDownloadSelector =
            "#ctl00_ctl00_MainFormContent_DownloadLinkForViewType, a[href*=\"DownloadRedirect.ashx\"], a[href*=\"DownloadRedirect\"], a[download]";
        const string previewIframeSelector =
            "iframe#ctl00_ctl00_MainFormContent_PreviewIframe_FilePreviewIframe";
        const string extensionReadySelector = $"{directDownloadSelector}, {previewIframeSelector}";

        var extensionFrame = page.FrameLocator("iframe#ctl00_ContentPlaceHolder_ExtensionIframe");
        var extensionReadyTimedOut = false;

        try
        {
            await AuthService.WaitObservedAsync(
                extensionFrame.Locator(extensionReadySelector).First.WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Attached,
                    Timeout = 12_000
                }),
                cancellationToken).ConfigureAwait(false);

            var extensionDownloadLocator = extensionFrame.Locator(directDownloadSelector).First;
            if (await AuthService.WaitObservedAsync(extensionDownloadLocator.CountAsync(), cancellationToken).ConfigureAwait(false) > 0)
            {
                var href = await AuthService.WaitObservedAsync(extensionDownloadLocator.GetAttributeAsync("href"), cancellationToken)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(href))
                {
                    var frameBaseUrl = await ResolveExtensionFrameBaseUrlAsync(page, cancellationToken).ConfigureAwait(false);
                    if (Uri.TryCreate(frameBaseUrl, UriKind.Absolute, out var frameBaseUri) &&
                        Uri.TryCreate(frameBaseUri, href.Trim(), out var resolvedUri))
                    {
                        var (tier2Saved, tier2Suggested) = await TryDownloadViaHttpStreamAsync(
                            httpClient,
                            resolvedUri.ToString(),
                            attachment.FileName,
                            tempPath,
                            cancellationToken).ConfigureAwait(false);
                        if (tier2Saved)
                        {
                            return tier2Suggested;
                        }

                        var (apiSaved, apiSuggested) = await TrySaveApiResponseAsync(
                            page.Context.APIRequest,
                            resolvedUri.ToString(),
                            attachment.FileName,
                            tempPath,
                            cancellationToken).ConfigureAwait(false);
                        if (apiSaved)
                        {
                            return apiSuggested;
                        }
                    }
                }
            }
        }
        catch (TimeoutException)
        {
            extensionReadyTimedOut = true;
        }
        catch (PlaywrightException)
        {
            // Fall through to WOPI inspection or click-based Playwright download fallback.
        }

        var (wopiSaved, wopiSuggested) = await TryDownloadWopiAttachmentAsync(
            page,
            httpClient,
            extensionFrame,
            attachment,
            tempPath,
            waitForPreviewIframe: !extensionReadyTimedOut,
            cancellationToken).ConfigureAwait(false);
        if (wopiSaved)
        {
            return wopiSuggested;
        }

        // Tier 3: Fall back to clicking a download button/link and waiting for Playwright's download event.
        var clickable = await FindDownloadControlAsync(page, cancellationToken).ConfigureAwait(false);
        if (clickable is null)
        {
            throw new InvalidOperationException(
                $"Could not locate a downloadable payload or button for '{attachment.FileName}' ({attachment.DownloadUrl}).");
        }

        var download = await AuthService.WaitObservedAsync(
            page.RunAndWaitForDownloadAsync(
                async () => await clickable.ClickAsync(new LocatorClickOptions { Timeout = 10_000 }).ConfigureAwait(false),
                new PageRunAndWaitForDownloadOptions { Timeout = 30_000 }),
            cancellationToken).ConfigureAwait(false);

        try
        {
            await AuthService.WaitObservedAsync(download.SaveAsAsync(tempPath), cancellationToken).ConfigureAwait(false);
            if (!File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
            {
                throw new IOException($"Downloaded file for '{attachment.FileName}' was empty.");
            }

            return string.IsNullOrWhiteSpace(download.SuggestedFilename) ? null : download.SuggestedFilename;
        }
        finally
        {
            try
            {
                await download.DeleteAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best-effort cleanup of Playwright temp download.
            }
        }
    }

    private static async Task<string> ResolveExtensionFrameBaseUrlAsync(IPage page, CancellationToken cancellationToken)
    {
        try
        {
            var iframeElement = await AuthService.WaitObservedAsync(
                page.Locator("iframe#ctl00_ContentPlaceHolder_ExtensionIframe").First.ElementHandleAsync(
                    new LocatorElementHandleOptions { Timeout = 2_000 }),
                cancellationToken).ConfigureAwait(false);
            if (iframeElement is not null)
            {
                var contentFrame = await AuthService.WaitObservedAsync(iframeElement.ContentFrameAsync(), cancellationToken)
                    .ConfigureAwait(false);
                if (contentFrame is not null && !string.IsNullOrWhiteSpace(contentFrame.Url))
                {
                    return contentFrame.Url;
                }
            }
        }
        catch (TimeoutException)
        {
            // Fall back to frame scan below.
        }
        catch (PlaywrightException)
        {
            // Fall back to frame scan below.
        }

        return page.Frames
                   .FirstOrDefault(f => f.Url.Contains("resource.itslearning.com/File/", StringComparison.OrdinalIgnoreCase))
                   ?.Url
               ?? page.Frames
                   .FirstOrDefault(f => f.Url.Contains("resource.itslearning.com", StringComparison.OrdinalIgnoreCase))
                   ?.Url
               ?? page.Url;
    }

    private async Task<(bool Saved, string? SuggestedFileName)> TryDownloadWopiAttachmentAsync(
        IPage page,
        HttpClient httpClient,
        IFrameLocator extensionFrame,
        Attachment attachment,
        string tempPath,
        bool waitForPreviewIframe,
        CancellationToken cancellationToken)
    {
        const string wopiFormSelector =
            "form#office_form, form[name=\"office_form\"], form[action*=\"WOPISrc\" i]";

        string? action = null;
        string? accessToken = null;

        if (waitForPreviewIframe)
        {
            var previewForm = extensionFrame
                .FrameLocator("iframe#ctl00_ctl00_MainFormContent_PreviewIframe_FilePreviewIframe")
                .Locator(wopiFormSelector)
                .First;

            try
            {
                await AuthService.WaitObservedAsync(
                    previewForm.WaitForAsync(new LocatorWaitForOptions
                    {
                        State = WaitForSelectorState.Attached,
                        Timeout = 12_000
                    }),
                    cancellationToken).ConfigureAwait(false);

                var tokenInput = previewForm.Locator("input[name=\"access_token\"]").First;
                await AuthService.WaitObservedAsync(
                    tokenInput.WaitForAsync(new LocatorWaitForOptions
                    {
                        State = WaitForSelectorState.Attached,
                        Timeout = 5_000
                    }),
                    cancellationToken).ConfigureAwait(false);

                action = await AuthService.WaitObservedAsync(
                    previewForm.GetAttributeAsync("action", new LocatorGetAttributeOptions { Timeout = 5_000 }),
                    cancellationToken).ConfigureAwait(false);
                accessToken = await AuthService.WaitObservedAsync(
                    tokenInput.GetAttributeAsync("value", new LocatorGetAttributeOptions { Timeout = 5_000 }),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Fall back to scanning frames below.
            }
            catch (PlaywrightException)
            {
                // Fall back to scanning frames below.
            }
        }

        if (string.IsNullOrWhiteSpace(action) || string.IsNullOrWhiteSpace(accessToken))
        {
            foreach (var frame in page.Frames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var form = frame.Locator(wopiFormSelector).First;
                    if (await AuthService.WaitObservedAsync(form.CountAsync(), cancellationToken).ConfigureAwait(false) == 0)
                    {
                        continue;
                    }

                    var tokenInput = form.Locator("input[name=\"access_token\"]").First;
                    if (await AuthService.WaitObservedAsync(tokenInput.CountAsync(), cancellationToken).ConfigureAwait(false) == 0)
                    {
                        continue;
                    }

                    var candidateAction = await AuthService.WaitObservedAsync(
                        form.GetAttributeAsync("action", new LocatorGetAttributeOptions { Timeout = 2_000 }),
                        cancellationToken).ConfigureAwait(false);
                    var candidateToken = await AuthService.WaitObservedAsync(
                        tokenInput.GetAttributeAsync("value", new LocatorGetAttributeOptions { Timeout = 2_000 }),
                        cancellationToken).ConfigureAwait(false);

                    if (!string.IsNullOrWhiteSpace(candidateAction) && !string.IsNullOrWhiteSpace(candidateToken))
                    {
                        action = candidateAction;
                        accessToken = candidateToken;
                        break;
                    }
                }
                catch (TimeoutException)
                {
                    // Continue probing remaining frames.
                }
                catch (PlaywrightException)
                {
                    // Frame navigated or detached; continue probing remaining frames.
                }
            }
        }

        if (string.IsNullOrWhiteSpace(action) || string.IsNullOrWhiteSpace(accessToken))
        {
            return (false, null);
        }

        try
        {
            var contentsUrl = TryBuildWopiContentsUrl(action, accessToken);
            if (contentsUrl is not null &&
                Uri.TryCreate(contentsUrl, UriKind.Absolute, out var contentsUri) &&
                IsAllowedWopiHost(contentsUri))
            {
                var (saved, suggested) = await TryDownloadViaHttpStreamAsync(
                    httpClient,
                    contentsUrl,
                    attachment.FileName,
                    tempPath,
                    cancellationToken).ConfigureAwait(false);
                if (saved)
                {
                    return (true, suggested);
                }
            }

            var checkFileInfoUrl = TryBuildWopiCheckFileInfoUrl(action, accessToken);
            if (checkFileInfoUrl is not null &&
                Uri.TryCreate(checkFileInfoUrl, UriKind.Absolute, out var infoUri) &&
                IsAllowedWopiHost(infoUri))
            {
                var infoResponse = await AuthService.WaitObservedAsync(
                    page.Context.APIRequest.GetAsync(checkFileInfoUrl),
                    cancellationToken).ConfigureAwait(false);
                try
                {
                    if (infoResponse.Ok)
                    {
                        var infoJson = await AuthService.WaitObservedAsync(infoResponse.TextAsync(), cancellationToken)
                            .ConfigureAwait(false);
                        var downloadUrl = TryExtractWopiDownloadUrl(infoJson);
                        if (downloadUrl is not null &&
                            Uri.TryCreate(downloadUrl, UriKind.Absolute, out var downloadUri) &&
                            IsAllowedWopiHost(downloadUri))
                        {
                            var (saved, suggested) = await TryDownloadViaHttpStreamAsync(
                                httpClient,
                                downloadUrl,
                                attachment.FileName,
                                tempPath,
                                cancellationToken).ConfigureAwait(false);
                            if (saved)
                            {
                                return (true, suggested);
                            }
                        }
                    }
                }
                finally
                {
                    await infoResponse.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        catch (TimeoutException)
        {
            return (false, null);
        }
        catch (PlaywrightException)
        {
            return (false, null);
        }

        return (false, null);
    }

    private static async Task<(bool Saved, string? SuggestedFileName)> TryDownloadViaHttpStreamAsync(
        HttpClient httpClient,
        string url,
        string fileName,
        string tempPath,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return (false, null);
            }

            var contentType = response.Content.Headers.ContentType?.ToString();
            var contentDisposition = response.Content.Headers.TryGetValues("Content-Disposition", out var dispositionValues)
                ? string.Join("; ", dispositionValues)
                : response.Content.Headers.ContentDisposition?.ToString();
            var suggestedFileName = AttachmentDownloadOrchestrator.TryExtractFileNameFromContentDisposition(contentDisposition);

            if (IsViewerWrapperUrl(url) &&
                !HasAttachmentDisposition(contentDisposition) &&
                IsHtmlContentType(contentType))
            {
                return (false, null);
            }

            if (!IsFilePayload(contentType, contentDisposition, fileName))
            {
                return (false, null);
            }

            long totalBytes = 0;
            await using (var networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var fileStream = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                DownloadBufferSize,
                useAsync: true))
            {
                var buffer = new byte[DownloadBufferSize];
                int bytesRead;
                while ((bytesRead = await networkStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    totalBytes += bytesRead;
                }
            }

            if (totalBytes == 0)
            {
                TryDeleteTempFile(tempPath);
                return (false, null);
            }

            return (true, suggestedFileName);
        }
        catch (HttpRequestException)
        {
            TryDeleteTempFile(tempPath);
            return (false, null);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryDeleteTempFile(tempPath);
            return (false, null);
        }
    }

    private static async Task<(bool Saved, string? SuggestedFileName)> TrySaveApiResponseAsync(
        IAPIRequestContext apiRequest,
        string url,
        string fileName,
        string tempPath,
        CancellationToken cancellationToken)
    {
        var response = await AuthService.WaitObservedAsync(apiRequest.GetAsync(url), cancellationToken)
            .ConfigureAwait(false);
        try
        {
            if (!response.Ok)
            {
                return (false, null);
            }

            var contentType = GetHeaderValue(response.Headers, "content-type");
            var contentDisposition = GetHeaderValue(response.Headers, "content-disposition");
            var suggestedFileName = AttachmentDownloadOrchestrator.TryExtractFileNameFromContentDisposition(contentDisposition);

            if (IsViewerWrapperUrl(url) &&
                !HasAttachmentDisposition(contentDisposition) &&
                IsHtmlContentType(contentType))
            {
                return (false, null);
            }

            if (!IsFilePayload(contentType, contentDisposition, fileName))
            {
                return (false, null);
            }

            var bytes = await AuthService.WaitObservedAsync(response.BodyAsync(), cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                return (false, null);
            }

            await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken).ConfigureAwait(false);
            return (true, suggestedFileName);
        }
        finally
        {
            await response.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<ILocator?> FindDownloadControlAsync(IPage page, CancellationToken cancellationToken)
    {
        string[] selectors =
        [
            "#ctl00_ctl00_MainFormContent_DownloadLinkForViewType",
            "a[href*=\"DownloadRedirect.ashx\"]",
            "a[href*=\"DownloadRedirect\"]",
            "a[download]",
            "#downloadModelButton",
            "button[title*=\"Download\" i]",
            "button[aria-label*=\"Download\" i]",
            "button:has-text(\"Download\")",
            "a:has-text(\"Download\")",
            "button:has-text(\"Hent\")",
            "a:has-text(\"Hent\")",
            "button:has-text(\"Last ned\")",
            "a:has-text(\"Last ned\")",
            "button:has-text(\"Ladda ner\")",
            "a:has-text(\"Ladda ner\")",
            "button:has-text(\"Herunterladen\")",
            "a:has-text(\"Herunterladen\")"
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
                    if (await AuthService.WaitObservedAsync(locator.CountAsync(), cancellationToken).ConfigureAwait(false) > 0 &&
                        await AuthService.WaitObservedAsync(locator.IsVisibleAsync(), cancellationToken).ConfigureAwait(false))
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

    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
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
