using ItslearningDownloader.Configuration;

namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Represents the current status of the persisted Playwright auth session file.
/// </summary>
public sealed record SessionStatus(bool Exists, string AuthFilePath, DateTimeOffset? LastModifiedUtc, bool IsCorrupt = false);

/// <summary>
/// Loads and saves configuration and inspects saved auth session metadata.
/// </summary>
public interface IConfigService
{
    /// <summary>
    /// Loads configuration from .env or environment variables without throwing when values are missing.
    /// </summary>
    AppConfig Load();

    /// <summary>
    /// Saves the itslearning URL and Obsidian vault path to .env.
    /// </summary>
    string Save(string? itslearningUrl, string? obsidianVaultPath);

    /// <summary>
    /// Gets the resolved auth.json path and whether a saved session exists.
    /// </summary>
    SessionStatus GetSessionStatus();
}
