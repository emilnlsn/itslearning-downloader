using ItslearningDownloader.Auth;
using ItslearningDownloader.Models;

namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Wraps <see cref="PlaywrightBrowserHelper"/> on background threads.
/// </summary>
public sealed class PlaywrightBrowserSetupService : IBrowserSetupService
{
    /// <inheritdoc />
    public Task<bool> IsChromiumInstalledAsync(CancellationToken cancellationToken = default)
        => Task.Run(() => PlaywrightBrowserHelper.IsChromiumInstalledAsync(cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task InstallChromiumAsync(IProgress<SyncProgress>? progress = null, CancellationToken cancellationToken = default)
        => Task.Run(() => PlaywrightBrowserHelper.InstallChromiumAsync(progress, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public bool IsMissingBrowserError(Exception exception)
        => PlaywrightBrowserHelper.IsMissingBrowserException(exception);
}
