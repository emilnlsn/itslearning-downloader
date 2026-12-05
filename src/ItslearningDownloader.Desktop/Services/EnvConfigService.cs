using ItslearningDownloader.Configuration;

namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Persists application settings in .env and inspects auth.json beside it.
/// </summary>
public sealed class EnvConfigService : IConfigService
{
    /// <inheritdoc />
    public AppConfig Load() => AppConfig.LoadOrDefault();

    /// <inheritdoc />
    public string Save(string? itslearningUrl, string? obsidianVaultPath)
        => AppConfig.SaveToEnvFile(itslearningUrl, obsidianVaultPath);

    /// <inheritdoc />
    public SessionStatus GetSessionStatus()
    {
        var authFilePath = AppConfig.ResolveDefaultAuthFilePath();
        if (!File.Exists(authFilePath))
        {
            return new SessionStatus(false, authFilePath, null);
        }

        var lastWrite = new DateTimeOffset(File.GetLastWriteTimeUtc(authFilePath), TimeSpan.Zero);
        return new SessionStatus(true, authFilePath, lastWrite);
    }
}
