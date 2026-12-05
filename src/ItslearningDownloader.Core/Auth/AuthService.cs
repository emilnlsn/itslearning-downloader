using System.Text;
using System.Text.Json;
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
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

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
        "/error",
        "/default.aspx",
        "sessionexpired",
        "accessdenied",
        "cookiecheck",
        "shibboleth",
        "externalcallback",
        "logincallback",
        "authcallback",
        "/auth/",
        "/account/",
        "maintenance"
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

        if (!string.Equals(currentUrl.Scheme, baseUrl.Scheme, StringComparison.OrdinalIgnoreCase) ||
            currentUrl.Port != baseUrl.Port ||
            !string.Equals(currentUrl.Host, baseUrl.Host, StringComparison.OrdinalIgnoreCase))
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
    /// Checks whether the saved Playwright storage state file exists and contains valid JSON object data.
    /// </summary>
    public static bool IsValidStorageStateFile(string authFilePath)
    {
        if (string.IsNullOrWhiteSpace(authFilePath) || !File.Exists(authFilePath))
        {
            return false;
        }

        try
        {
            var info = new FileInfo(authFilePath);
            if (info.Length == 0)
            {
                return false;
            }

            using var stream = File.OpenRead(authFilePath);
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static async Task SaveStorageStateAtomicallyAsync(
        IBrowserContext context,
        string authFilePath,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(authFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var stateJson = await WaitObservedAsync(context.StorageStateAsync(), cancellationToken).ConfigureAwait(false);
        var tempPath = $"{authFilePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            await File.WriteAllTextAsync(tempPath, stateJson, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, authFilePath, overwrite: true);
        }
        catch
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
                // Best-effort cleanup of temp file.
            }

            throw;
        }
    }

    internal static async Task WaitObservedAsync(Task task, CancellationToken cancellationToken)
    {
        try
        {
            await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    internal static async Task<T> WaitObservedAsync<T>(Task<T> task, CancellationToken cancellationToken)
    {
        try
        {
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    /// <summary>
    /// Launches a headed Chromium browser for interactive SSO login and saves the resulting session state.
    /// </summary>
    public Task<string> LoginAsync(
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return LoginAsync(existingPlaywright: null, progress, cancellationToken);
    }

    internal async Task<string> LoginAsync(
        IPlaywright? existingPlaywright,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(new SyncProgress(
            $"Launching Chromium for {ItslearningUrl}. Please complete SSO login in the browser window...",
            Stage: "Auth"));

        IPlaywright? ownedPlaywright = null;
        var playwright = existingPlaywright;
        if (playwright is null)
        {
            ownedPlaywright = await Playwright.CreateAsync().ConfigureAwait(false);
            playwright = ownedPlaywright;
        }

        try
        {
            await using var browser = await WaitObservedAsync(
                playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = false }),
                cancellationToken).ConfigureAwait(false);

            using var cancelRegistration = cancellationToken.Register(() => _ = browser.CloseAsync());

            await using var context = await WaitObservedAsync(browser.NewContextAsync(), cancellationToken)
                .ConfigureAwait(false);
            var page = await WaitObservedAsync(context.NewPageAsync(), cancellationToken)
                .ConfigureAwait(false);

            await WaitObservedAsync(
                page.GotoAsync(ItslearningUrl.ToString(), new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded
                }),
                cancellationToken).ConfigureAwait(false);

            if (!IsDashboardUrl(ItslearningUrl, page.Url))
            {
                await WaitObservedAsync(
                    page.WaitForURLAsync(
                        url => IsDashboardUrl(ItslearningUrl, url),
                        new PageWaitForURLOptions
                        {
                            Timeout = (float)LoginTimeout.TotalMilliseconds,
                            WaitUntil = WaitUntilState.Load
                        }),
                    cancellationToken).ConfigureAwait(false);
            }

            try
            {
                await WaitObservedAsync(
                    page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions
                    {
                        Timeout = 5_000
                    }),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Background requests may keep the network busy; Load state is sufficient.
            }

            await SaveStorageStateAtomicallyAsync(context, AuthFilePath, cancellationToken).ConfigureAwait(false);

            progress?.Report(new SyncProgress($"Saved authentication session to {AuthFilePath}", Stage: "Auth"));
            return AuthFilePath;
        }
        finally
        {
            ownedPlaywright?.Dispose();
        }
    }
}
