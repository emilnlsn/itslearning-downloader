using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ItslearningDownloader.Configuration;

namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Avalonia-backed implementation of native folder picking and file explorer integration.
/// </summary>
public sealed class AvaloniaPlatformService : IPlatformService
{
    private readonly Func<TopLevel?> _topLevelProvider;

    /// <summary>
    /// Initializes a new <see cref="AvaloniaPlatformService"/>.
    /// </summary>
    public AvaloniaPlatformService(Func<TopLevel?> topLevelProvider)
    {
        _topLevelProvider = topLevelProvider ?? throw new ArgumentNullException(nameof(topLevelProvider));
    }

    /// <inheritdoc />
    public async Task<string?> PickFolderAsync(string title, string? suggestedStartPath = null)
    {
        var topLevel = _topLevelProvider();
        if (topLevel?.StorageProvider is not { CanPickFolder: true } storageProvider)
        {
            return null;
        }

        IStorageFolder? suggestedFolder = null;
        if (!string.IsNullOrWhiteSpace(suggestedStartPath))
        {
            try
            {
                var expanded = AppConfig.ExpandPath(suggestedStartPath);
                if (Directory.Exists(expanded))
                {
                    suggestedFolder = await storageProvider.TryGetFolderFromPathAsync(ToFileUri(expanded));
                }
            }
            catch
            {
                // Ignore invalid suggested start paths and open picker at OS default location.
            }
        }

        var folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = suggestedFolder
        });

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    /// <inheritdoc />
    public void OpenFolder(string path)
    {
        var expanded = AppConfig.ExpandPath(path);
        if (!Directory.Exists(expanded))
        {
            throw new DirectoryNotFoundException($"Vault directory does not exist: '{expanded}'.");
        }

        LaunchTarget(expanded);
    }

    /// <inheritdoc />
    public void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("URL must be a valid HTTP or HTTPS address.", nameof(url));
        }

        LaunchTarget(uri.ToString());
    }

    /// <inheritdoc />
    public async Task CopyTextAsync(string text)
    {
        var clipboard = _topLevelProvider()?.Clipboard
            ?? throw new InvalidOperationException("System clipboard is not available.");
        await clipboard.SetTextAsync(text);
    }

    /// <summary>
    /// Converts a local filesystem path into a properly escaped <c>file://</c> URI,
    /// preserving special characters such as <c>#</c>, <c>?</c>, and <c>%</c>.
    /// </summary>
    public static Uri ToFileUri(string localPath)
    {
        var fullPath = Path.GetFullPath(localPath);
        var normalized = fullPath.Replace('\\', '/');

        if (normalized.StartsWith("//", StringComparison.Ordinal))
        {
            var uncParts = normalized.TrimStart('/').Split('/');
            var host = uncParts.Length > 0 ? uncParts[0] : string.Empty;
            var encodedTail = string.Join("/", uncParts.Skip(1).Select(Uri.EscapeDataString));
            return new Uri($"file://{host}/{encodedTail}");
        }

        if (normalized.Length >= 2 && normalized[1] == ':' && char.IsAsciiLetter(normalized[0]))
        {
            var drive = normalized[..2];
            var rest = normalized[2..].TrimStart('/');
            var encodedRest = string.IsNullOrEmpty(rest)
                ? string.Empty
                : string.Join("/", rest.Split('/').Select(Uri.EscapeDataString));
            return new Uri($"file:///{drive}/{encodedRest}");
        }

        var segments = normalized.TrimStart('/').Split('/');
        var encodedPath = string.Join("/", segments.Select(Uri.EscapeDataString));
        return new Uri($"file:///{encodedPath}");
    }

    private static void LaunchTarget(string target)
    {
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo(target)
            {
                UseShellExecute = true
            });
        }
        else if (OperatingSystem.IsMacOS())
        {
            using var process = Process.Start(new ProcessStartInfo("open")
            {
                ArgumentList = { target },
                UseShellExecute = false
            });
            if (process is null)
            {
                throw new InvalidOperationException($"Failed to open '{target}'.");
            }
        }
        else
        {
            using var process = Process.Start(new ProcessStartInfo("xdg-open")
            {
                ArgumentList = { target },
                UseShellExecute = false
            });
            if (process is null)
            {
                throw new InvalidOperationException($"Failed to open '{target}'.");
            }
        }
    }
}
