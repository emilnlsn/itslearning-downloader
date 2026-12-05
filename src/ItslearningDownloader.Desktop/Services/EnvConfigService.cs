using ItslearningDownloader.Auth;
using ItslearningDownloader.Configuration;

namespace ItslearningDownloader.Desktop.Services;

/// <summary>
/// Persists application settings in .env and inspects auth.json beside it.
/// </summary>
public sealed class EnvConfigService : IConfigService
{
    /// <inheritdoc />
    public AppConfig Load() => AppConfig.LoadOrDefault(envFilePath: ResolveDesktopEnvFilePath());

    /// <inheritdoc />
    public string Save(string? itslearningUrl, string? obsidianVaultPath)
        => AppConfig.SaveToEnvFile(itslearningUrl, obsidianVaultPath, envFilePath: ResolveDesktopEnvFilePath());

    /// <inheritdoc />
    public SessionStatus GetSessionStatus()
    {
        var authFilePath = AppConfig.ResolveDefaultAuthFilePath(envFilePath: ResolveDesktopEnvFilePath());
        if (!File.Exists(authFilePath))
        {
            return new SessionStatus(false, authFilePath, null);
        }

        var lastWrite = new DateTimeOffset(File.GetLastWriteTimeUtc(authFilePath), TimeSpan.Zero);
        var isValid = AuthService.IsValidStorageStateFile(authFilePath);
        return new SessionStatus(isValid, authFilePath, lastWrite, IsCorrupt: !isValid);
    }

    /// <summary>
    /// Resolves the desktop configuration .env path, adopting a workspace/project .env if present
    /// or falling back to a stable per-user application config directory.
    /// </summary>
    public static string ResolveDesktopEnvFilePath(string? startDirectory = null)
    {
        var baseDirectory = Path.GetFullPath(startDirectory ?? Directory.GetCurrentDirectory());
        var current = new DirectoryInfo(baseDirectory);

        while (current is not null)
        {
            var candidateEnv = Path.Combine(current.FullName, ".env");
            var candidateSolution = Path.Combine(current.FullName, "ItslearningDownloader.slnx");
            if (File.Exists(candidateSolution) || AppConfig.ContainsAppKeys(candidateEnv))
            {
                return candidateEnv;
            }

            current = current.Parent;
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        if (string.IsNullOrWhiteSpace(appData))
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            appData = Path.Combine(userProfile, ".config");
        }

        return Path.Combine(appData, "ItslearningDownloader", ".env");
    }
}
