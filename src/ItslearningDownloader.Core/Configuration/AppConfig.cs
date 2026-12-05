using System.Text;

namespace ItslearningDownloader.Configuration;

/// <summary>
/// Application configuration loaded from environment variables and optional .env files.
/// </summary>
public sealed record AppConfig(string ObsidianVaultPath, string? ItslearningUrl)
{
    private const string VaultPathKey = "OBSIDIAN_VAULT_PATH";
    private const string ItslearningUrlKey = "ITSLEARNING_URL";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    /// <summary>
    /// Expands a leading tilde (~) to the user's home directory and resolves a full path.
    /// </summary>
    public static string ExpandPath(string path, string? userProfileOverride = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
        }

        var trimmed = path.Trim();
        var userProfile = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (trimmed == "~")
        {
            if (string.IsNullOrWhiteSpace(userProfile))
            {
                throw new InvalidOperationException("Unable to determine the user's home directory to expand '~'.");
            }

            return Path.GetFullPath(userProfile);
        }

        if (trimmed.StartsWith("~/", StringComparison.Ordinal) ||
            trimmed.StartsWith("~\\", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(userProfile))
            {
                throw new InvalidOperationException("Unable to determine the user's home directory to expand '~'.");
            }

            var relative = trimmed[2..]
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);
            return Path.GetFullPath(Path.Combine(userProfile, relative));
        }

        return Path.GetFullPath(trimmed);
    }

    /// <summary>
    /// Loads configuration from environment variables, falling back to a .env file without clobbering existing values.
    /// </summary>
    public static AppConfig LoadFromEnvironment(string? envFilePath = null)
    {
        LoadEnvFile(envFilePath);

        var vaultPath = Environment.GetEnvironmentVariable("OBSIDIAN_VAULT_PATH");
        if (string.IsNullOrWhiteSpace(vaultPath))
        {
            throw new InvalidOperationException("OBSIDIAN_VAULT_PATH environment variable is not set.");
        }

        var itslearningUrl = Environment.GetEnvironmentVariable("ITSLEARNING_URL");
        return new AppConfig(ExpandPath(vaultPath), itslearningUrl);
    }

    /// <summary>
    /// Loads and validates ITSLEARNING_URL from environment variables or a .env file.
    /// </summary>
    public static string LoadItslearningUrl(string? envFilePath = null)
    {
        LoadEnvFile(envFilePath);

        var itslearningUrl = Environment.GetEnvironmentVariable("ITSLEARNING_URL");
        if (string.IsNullOrWhiteSpace(itslearningUrl))
        {
            throw new InvalidOperationException("ITSLEARNING_URL environment variable is not set.");
        }

        var trimmed = itslearningUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"ITSLEARNING_URL '{trimmed}' is not a valid HTTP/HTTPS URL.");
        }

        return trimmed;
    }

    /// <summary>
    /// Resolves the target .env file path by walking up from <paramref name="startDirectory"/> or falling back to that directory.
    /// </summary>
    public static string ResolveEnvFilePath(string? envFilePath = null, string? startDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(envFilePath))
        {
            return Path.GetFullPath(envFilePath.Trim());
        }

        var baseDirectory = Path.GetFullPath(startDirectory ?? Directory.GetCurrentDirectory());
        var current = new DirectoryInfo(baseDirectory);

        while (current is not null)
        {
            var candidateEnv = Path.Combine(current.FullName, ".env");
            if (File.Exists(candidateEnv))
            {
                return candidateEnv;
            }

            current = current.Parent;
        }

        return Path.Combine(baseDirectory, ".env");
    }

    /// <summary>
    /// Loads ITSLEARNING_URL and OBSIDIAN_VAULT_PATH from a .env file or environment variables without throwing if missing.
    /// </summary>
    public static AppConfig LoadOrDefault(string? envFilePath = null, string? startDirectory = null)
    {
        var resolvedEnvPath = ResolveEnvFilePath(envFilePath, startDirectory);
        var values = File.Exists(resolvedEnvPath)
            ? ParseEnvFileValues(File.ReadAllLines(resolvedEnvPath))
            : new Dictionary<string, string>(StringComparer.Ordinal);

        var envUrl = Environment.GetEnvironmentVariable(ItslearningUrlKey);
        var envVault = Environment.GetEnvironmentVariable(VaultPathKey);

        var vaultPath = !string.IsNullOrWhiteSpace(envVault)
            ? envVault
            : values.TryGetValue(VaultPathKey, out var fileVault)
                ? fileVault
                : string.Empty;

        var itslearningUrl = !string.IsNullOrWhiteSpace(envUrl)
            ? envUrl
            : values.TryGetValue(ItslearningUrlKey, out var fileUrl)
                ? fileUrl
                : string.Empty;

        return new AppConfig(vaultPath.Trim(), itslearningUrl.Trim());
    }

    /// <summary>
    /// Saves ITSLEARNING_URL and OBSIDIAN_VAULT_PATH to the resolved .env file while preserving existing entries and comments.
    /// </summary>
    public static string SaveToEnvFile(
        string? itslearningUrl,
        string? obsidianVaultPath,
        string? envFilePath = null,
        string? startDirectory = null)
    {
        var resolvedEnvPath = ResolveEnvFilePath(envFilePath, startDirectory);
        var directory = Path.GetDirectoryName(resolvedEnvPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var normalizedUrl = StripNewlines(itslearningUrl).Trim();
        var normalizedVault = StripNewlines(obsidianVaultPath).Trim();

        var existingLines = File.Exists(resolvedEnvPath)
            ? File.ReadAllLines(resolvedEnvPath).ToList()
            : new List<string>();

        var updatedUrl = false;
        var updatedVault = false;

        for (var i = 0; i < existingLines.Count; i++)
        {
            if (TryParseEnvKey(existingLines[i], out var key))
            {
                if (string.Equals(key, ItslearningUrlKey, StringComparison.Ordinal))
                {
                    existingLines[i] = $"{ItslearningUrlKey}={FormatEnvValue(normalizedUrl)}";
                    updatedUrl = true;
                }
                else if (string.Equals(key, VaultPathKey, StringComparison.Ordinal))
                {
                    existingLines[i] = $"{VaultPathKey}={FormatEnvValue(normalizedVault)}";
                    updatedVault = true;
                }
            }
        }

        if (!updatedUrl)
        {
            existingLines.Add($"{ItslearningUrlKey}={FormatEnvValue(normalizedUrl)}");
        }

        if (!updatedVault)
        {
            existingLines.Add($"{VaultPathKey}={FormatEnvValue(normalizedVault)}");
        }

        var content = string.Join("\n", existingLines) + "\n";
        var tempPath = $"{resolvedEnvPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, Utf8NoBom);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, resolvedEnvPath, overwrite: true);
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

        Environment.SetEnvironmentVariable(
            ItslearningUrlKey,
            string.IsNullOrWhiteSpace(normalizedUrl) ? null : normalizedUrl);
        Environment.SetEnvironmentVariable(
            VaultPathKey,
            string.IsNullOrWhiteSpace(normalizedVault) ? null : normalizedVault);

        return resolvedEnvPath;
    }

    /// <summary>
    /// Resolves the default path for auth.json beside the active .env file or current directory.
    /// </summary>
    public static string ResolveDefaultAuthFilePath(string? envFilePath = null, string? startDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(envFilePath))
        {
            var fullEnvPath = Path.GetFullPath(envFilePath.Trim());
            var envDir = Path.GetDirectoryName(fullEnvPath) ?? fullEnvPath;
            return Path.Combine(envDir, "auth.json");
        }

        var baseDirectory = Path.GetFullPath(startDirectory ?? Directory.GetCurrentDirectory());
        var current = new DirectoryInfo(baseDirectory);

        while (current is not null)
        {
            var candidateEnv = Path.Combine(current.FullName, ".env");
            if (File.Exists(candidateEnv))
            {
                return Path.Combine(current.FullName, "auth.json");
            }

            current = current.Parent;
        }

        return Path.Combine(baseDirectory, "auth.json");
    }

    private static Dictionary<string, string> ParseEnvFileValues(IEnumerable<string> lines)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in lines)
        {
            if (!TryParseEnvKeyAndValue(rawLine, out var key, out var value))
            {
                continue;
            }

            result[key] = value;
        }

        return result;
    }

    private static bool TryParseEnvKey(string rawLine, out string key)
    {
        return TryParseEnvKeyAndValue(rawLine, out key, out _);
    }

    private static bool TryParseEnvKeyAndValue(string rawLine, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;

        var trimmed = rawLine.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
        {
            return false;
        }

        if (trimmed.StartsWith("export ", StringComparison.Ordinal))
        {
            trimmed = trimmed["export ".Length..].TrimStart();
        }

        var equalsIndex = trimmed.IndexOf('=');
        if (equalsIndex <= 0)
        {
            return false;
        }

        key = trimmed[..equalsIndex].Trim();
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        var rawValue = trimmed[(equalsIndex + 1)..].Trim();
        if (rawValue.Length >= 2 && rawValue.StartsWith('"') && rawValue.EndsWith('"'))
        {
            value = rawValue[1..^1]
                .Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal);
        }
        else if (rawValue.Length >= 2 && rawValue.StartsWith('\'') && rawValue.EndsWith('\''))
        {
            value = rawValue[1..^1];
        }
        else
        {
            value = rawValue;
        }

        return true;
    }

    /// <summary>
    /// Checks whether a .env file defines any known application configuration keys.
    /// </summary>
    public static bool ContainsAppKeys(string envFilePath)
    {
        if (string.IsNullOrWhiteSpace(envFilePath) || !File.Exists(envFilePath))
        {
            return false;
        }

        var values = ParseEnvFileValues(File.ReadAllLines(envFilePath));
        return values.ContainsKey(ItslearningUrlKey) || values.ContainsKey(VaultPathKey);
    }

    private static string StripNewlines(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Replace("\r", string.Empty, StringComparison.Ordinal)
                    .Replace("\n", string.Empty, StringComparison.Ordinal);
    }

    private static string FormatEnvValue(string value)
    {
        var cleanValue = StripNewlines(value);
        if (string.IsNullOrEmpty(cleanValue))
        {
            return string.Empty;
        }

        var needsQuotes = cleanValue.Any(ch => char.IsWhiteSpace(ch) || ch == '#' || ch == '"' || ch == '\'' || ch == '=');
        if (!needsQuotes)
        {
            return cleanValue;
        }

        var escaped = cleanValue
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }

    private static void LoadEnvFile(string? envFilePath)
    {
        if (!string.IsNullOrWhiteSpace(envFilePath))
        {
            var fullPath = Path.GetFullPath(envFilePath.Trim());
            if (File.Exists(fullPath))
            {
                DotNetEnv.Env.NoClobber().Load(fullPath);
            }

            return;
        }

        var resolvedPath = ResolveEnvFilePath();
        if (File.Exists(resolvedPath))
        {
            DotNetEnv.Env.NoClobber().Load(resolvedPath);
        }
    }
}
