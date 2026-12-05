using System.Diagnostics;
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

        using var playwright = await AuthService.WaitObservedAsync(Playwright.CreateAsync(), cancellationToken)
            .ConfigureAwait(false);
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

        if (TryLocatePlaywrightCli(out var nodePath, out var cliJsPath))
        {
            await InstallViaNodeProcessAsync(nodePath, cliJsPath, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var result = await AuthService.WaitObservedAsync(
                Task.Run(() => new Microsoft.Playwright.Program().RunWithResult(["install", "chromium"])),
                cancellationToken).ConfigureAwait(false);

            if (result.ExitCode != 0)
            {
                var details = !string.IsNullOrWhiteSpace(result.StandardError)
                    ? result.StandardError.Trim()
                    : result.StandardOutput?.Trim();
                var suffix = string.IsNullOrWhiteSpace(details) ? string.Empty : $" Details: {details}";
                throw new InvalidOperationException(
                    $"Playwright Chromium installation failed with exit code {result.ExitCode}.{suffix}");
            }
        }

        progress?.Report(new SyncProgress("Playwright Chromium installed successfully.", Stage: "Playwright"));
    }

    private static async Task InstallViaNodeProcessAsync(
        string nodePath,
        string cliJsPath,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(nodePath)
        {
            ArgumentList = { cliJsPath, "install", "chromium" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start Playwright CLI process.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best-effort process cleanup on cancellation.
            }

            _ = stdoutTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            _ = stderrTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            throw;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            var details = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout.Trim();
            var suffix = string.IsNullOrWhiteSpace(details) ? string.Empty : $" Details: {details}";
            throw new InvalidOperationException(
                $"Playwright Chromium installation failed with exit code {process.ExitCode}.{suffix}");
        }
    }

    private static bool TryLocatePlaywrightCli(out string nodePath, out string cliJsPath)
    {
        nodePath = string.Empty;
        cliJsPath = string.Empty;

        var candidateRoots = new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Playwright).Assembly.Location)
        };

        var nodeBinaryName = OperatingSystem.IsWindows() ? "node.exe" : "node";

        foreach (var root in candidateRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var playwrightDir = Path.Combine(root, ".playwright");
            var candidateCli = Path.Combine(playwrightDir, "package", "cli.js");
            var nodeRoot = Path.Combine(playwrightDir, "node");
            if (!File.Exists(candidateCli) || !Directory.Exists(nodeRoot))
            {
                continue;
            }

            foreach (var dir in Directory.EnumerateDirectories(nodeRoot))
            {
                var candidateNode = Path.Combine(dir, nodeBinaryName);
                if (File.Exists(candidateNode))
                {
                    nodePath = candidateNode;
                    cliJsPath = candidateCli;
                    return true;
                }
            }
        }

        return false;
    }
}
