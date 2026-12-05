namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Provides native desktop folder picking and file manager launching.
/// </summary>
public interface IPlatformService
{
    /// <summary>
    /// Opens a native folder picker dialog and returns the selected local directory path, or null if cancelled.
    /// </summary>
    Task<string?> PickFolderAsync(string title, string? suggestedStartPath = null);

    /// <summary>
    /// Opens the specified directory in the operating system's file manager.
    /// </summary>
    void OpenFolder(string path);

    /// <summary>
    /// Opens an HTTP or HTTPS URL in the default web browser.
    /// </summary>
    void OpenUrl(string url);

    /// <summary>
    /// Copies the specified text to the system clipboard.
    /// </summary>
    Task CopyTextAsync(string text);
}
