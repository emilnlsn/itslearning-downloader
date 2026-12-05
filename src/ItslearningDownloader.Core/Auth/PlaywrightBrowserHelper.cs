using ItslearningDownloader.Models;
using Microsoft.Playwright;

namespace ItslearningDownloader.Auth;

/// <summary>
/// Checks and installs the Playwright Chromium browser binary needed for authentication and fetching.
/// </summary>
public static class PlaywrightBrowserHelper
{
    /// <summary>
    /// Checks whether the Playwright Chromium executable is installed on disk.
    /// </summary>
    public static async Task<bool> IsChromiumInstalledAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var playwright = await Playwright.CreateAsync().WaitAsync(cancellationToken);
        var executablePath = playwright.Chromium.ExecutablePath;
        return !string.IsNullOrWhiteSpace(executablePath) && File.Exists(executablePath);
    }

    /// <summary>
    /// Determines whether an exception indicates that Playwright's browser binary is missing.
    /// </summary>
    public static bool IsMissingBrowserException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PlaywrightException || !string.IsNullOrWhiteSpace(current.Message))
            {
                var message = current.Message;
                if (message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("playwright install", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("download new browsers", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Installs Playwright's Chromium browser binary using the embedded Playwright driver.
    /// </summary>
    public static async Task InstallChromiumAsync(
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new SyncProgress("Installing Playwright Chromium browser...", Stage: "Playwright"));

        var result = await Task.Run(
            () => new Microsoft.Playwright.Program().RunWithResult(["install", "chromium"]),
            cancellationToken);

        if (result.ExitCode != 0)
        {
            var details = !string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardError.Trim()
                : result.StandardOutput?.Trim();
            var suffix = string.IsNullOrWhiteSpace(details) ? string.Empty : $" Details: {details}";
            throw new InvalidOperationException(
                $"Playwright Chromium installation failed with exit code {result.ExitCode}.{suffix}");
        }

        progress?.Report(new SyncProgress("Playwright Chromium installed successfully.", Stage: "Playwright"));
    }
}
