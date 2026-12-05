using ItslearningDownloader.Models;

namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Checks and installs Playwright's Chromium binary.
/// </summary>
public interface IBrowserSetupService
{
    /// <summary>
    /// Checks whether Playwright Chromium is installed.
    /// </summary>
    Task<bool> IsChromiumInstalledAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs Playwright Chromium.
    /// </summary>
    Task InstallChromiumAsync(IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether an exception was caused by a missing Playwright browser binary.
    /// </summary>
    bool IsMissingBrowserError(Exception exception);
}
