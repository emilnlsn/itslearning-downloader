using ItslearningDownloader.Configuration;
using ItslearningDownloader.Models;
using Microsoft.Playwright;

namespace ItslearningDownloader.Auth;

/// <summary>
/// Manages interactive SSO login via Playwright Chromium and persists browser session state.
/// </summary>
public sealed class AuthService
{
    private static readonly TimeSpan DefaultLoginTimeout = TimeSpan.FromMinutes(5);

    private static readonly string[] AuthPathMarkers =
    [
        "elogin",
        "/login",
        "signin",
        "signout",
        "logout",
        "saml",
        "oauth",
        "oidc",
        "/sso",
        "wayf",
        "adfs",
        "federation",
        "autologin",
        "/error"
    ];

    /// <summary>
    /// Initializes a new <see cref="AuthService"/> instance.
    /// </summary>
    public AuthService(string itslearningUrl, string authFilePath, TimeSpan? loginTimeout = null)
    {
        if (string.IsNullOrWhiteSpace(itslearningUrl) ||
            !Uri.TryCreate(itslearningUrl.Trim(), UriKind.Absolute, out var parsedUrl) ||
            (parsedUrl.Scheme != Uri.UriSchemeHttp && parsedUrl.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Itslearning URL must be a valid HTTP or HTTPS URL.", nameof(itslearningUrl));
        }

        if (string.IsNullOrWhiteSpace(authFilePath))
        {
            throw new ArgumentException("Auth file path cannot be null or whitespace.", nameof(authFilePath));
        }

        var timeout = loginTimeout ?? DefaultLoginTimeout;
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(loginTimeout), "Login timeout must be positive.");
        }

        ItslearningUrl = parsedUrl;
        AuthFilePath = Path.GetFullPath(authFilePath.Trim());
        LoginTimeout = timeout;
    }

    /// <summary>
    /// Gets the configured itslearning base URL.
    /// </summary>
    public Uri ItslearningUrl { get; }

    /// <summary>
    /// Gets the destination file path for Playwright storage state.
    /// </summary>
    public string AuthFilePath { get; }

    /// <summary>
    /// Gets the maximum time to wait for the user to finish interactive SSO login.
    /// </summary>
    public TimeSpan LoginTimeout { get; }

    /// <summary>
    /// Creates an <see cref="AuthService"/> configured from environment variables and .env files.
    /// </summary>
    public static AuthService FromEnvironment(
        string? envFilePath = null,
        string? authFilePath = null,
        TimeSpan? loginTimeout = null)
    {
        var url = AppConfig.LoadItslearningUrl(envFilePath);
        var resolvedAuthPath = string.IsNullOrWhiteSpace(authFilePath)
            ? AppConfig.ResolveDefaultAuthFilePath(envFilePath)
            : authFilePath;

        return new AuthService(url, resolvedAuthPath, loginTimeout);
    }

    /// <summary>
    /// Determines whether the given URL string indicates an authenticated itslearning dashboard page.
    /// </summary>
    public static bool IsDashboardUrl(Uri baseUrl, string? currentUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);

        if (string.IsNullOrWhiteSpace(currentUrl) ||
            !Uri.TryCreate(currentUrl, UriKind.Absolute, out var parsedCurrent))
        {
            return false;
        }

        return IsDashboardUrl(baseUrl, parsedCurrent);
    }

    /// <summary>
    /// Determines whether the given URI indicates an authenticated itslearning dashboard page.
    /// </summary>
    public static bool IsDashboardUrl(Uri baseUrl, Uri currentUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        ArgumentNullException.ThrowIfNull(currentUrl);

        if (currentUrl.Scheme != Uri.UriSchemeHttp && currentUrl.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        if (!string.Equals(currentUrl.Host, baseUrl.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var path = currentUrl.AbsolutePath;
        if (string.IsNullOrWhiteSpace(path) || path == "/")
        {
            return false;
        }

        var lowerPath = path.ToLowerInvariant();
        if (lowerPath == "/index.aspx")
        {
            return false;
        }

        foreach (var marker in AuthPathMarkers)
        {
            if (lowerPath.Contains(marker, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Launches a headed Chromium browser for interactive SSO login and saves the resulting session state.
    /// </summary>
    public async Task<string> LoginAsync(
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(new SyncProgress(
            $"Launching Chromium for {ItslearningUrl}. Please complete SSO login in the browser window...",
            Stage: "Auth"));

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = false
        });

        await using var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();

        await page.GotoAsync(ItslearningUrl.ToString(), new PageGotoOptions
        {
            WaitUntil = WaitUntilState.DOMContentLoaded
        }).WaitAsync(cancellationToken);

        if (!IsDashboardUrl(ItslearningUrl, page.Url))
        {
            await page.WaitForURLAsync(
                url => IsDashboardUrl(ItslearningUrl, url),
                new PageWaitForURLOptions
                {
                    Timeout = (float)LoginTimeout.TotalMilliseconds,
                    WaitUntil = WaitUntilState.Load
                }).WaitAsync(cancellationToken);
        }

        try
        {
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions
            {
                Timeout = 5_000
            }).WaitAsync(cancellationToken);
        }
        catch (TimeoutException)
        {
            // Background requests may keep the network busy; Load state is sufficient.
        }

        var directory = Path.GetDirectoryName(AuthFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await context.StorageStateAsync(new BrowserContextStorageStateOptions
        {
            Path = AuthFilePath
        });

        progress?.Report(new SyncProgress($"Saved authentication session to {AuthFilePath}", Stage: "Auth"));
        return AuthFilePath;
    }
}
