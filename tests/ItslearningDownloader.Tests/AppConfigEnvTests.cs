using ItslearningDownloader.Configuration;

namespace ItslearningDownloader.Tests;

public sealed class AppConfigEnvTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string? _originalUrl;
    private readonly string? _originalVault;

    public AppConfigEnvTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"itslearning-env-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _originalUrl = Environment.GetEnvironmentVariable("ITSLEARNING_URL");
        _originalVault = Environment.GetEnvironmentVariable("OBSIDIAN_VAULT_PATH");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("ITSLEARNING_URL", _originalUrl);
        Environment.SetEnvironmentVariable("OBSIDIAN_VAULT_PATH", _originalVault);

        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveToEnvFile_CreatesNewFileAndQuotesValuesWithSpaces_AndLoadOrDefaultReadsThemBack()
    {
        var envPath = Path.Combine(_tempDir, ".env");
        var vaultPath = Path.Combine(_tempDir, "My Obsidian Vault");

        var savedPath = AppConfig.SaveToEnvFile(
            "https://sdu.itslearning.com",
            vaultPath,
            envFilePath: envPath);

        Assert.Equal(Path.GetFullPath(envPath), savedPath);
        Assert.True(File.Exists(envPath));

        var raw = File.ReadAllText(envPath);
        Assert.Contains("ITSLEARNING_URL=https://sdu.itslearning.com", raw);
        Assert.Contains($"OBSIDIAN_VAULT_PATH=\"{vaultPath}\"", raw);

        var loaded = AppConfig.LoadOrDefault(envFilePath: envPath);
        Assert.Equal("https://sdu.itslearning.com", loaded.ItslearningUrl);
        Assert.Equal(vaultPath, loaded.ObsidianVaultPath);
    }

    [Fact]
    public void SaveToEnvFile_UpdatesExistingKeysInPlace_WhilePreservingCommentsAndOtherKeys()
    {
        var envPath = Path.Combine(_tempDir, ".env");
        File.WriteAllText(
            envPath,
            "# User configuration\n" +
            "ITSLEARNING_URL=https://old.itslearning.com\n" +
            "CUSTOM_SETTING=keep-me\n" +
            "OBSIDIAN_VAULT_PATH=/old/vault\n");

        AppConfig.SaveToEnvFile(
            "https://new.itslearning.com",
            "/new/vault",
            envFilePath: envPath);

        var lines = File.ReadAllLines(envPath);
        Assert.Equal(
            [
                "# User configuration",
                "ITSLEARNING_URL=https://new.itslearning.com",
                "CUSTOM_SETTING=keep-me",
                "OBSIDIAN_VAULT_PATH=/new/vault"
            ],
            lines);
    }

    [Fact]
    public void LoadOrDefault_ReturnsEmptyStrings_WhenNoEnvFileOrVariablesExist()
    {
        Environment.SetEnvironmentVariable("ITSLEARNING_URL", null);
        Environment.SetEnvironmentVariable("OBSIDIAN_VAULT_PATH", null);

        var emptyEnv = Path.Combine(_tempDir, "missing", ".env");
        var loaded = AppConfig.LoadOrDefault(envFilePath: emptyEnv);

        Assert.Equal(string.Empty, loaded.ItslearningUrl);
        Assert.Equal(string.Empty, loaded.ObsidianVaultPath);
    }

    [Fact]
    public void ResolveEnvFilePath_FindsNearestEnvInParentDirectory()
    {
        var rootEnv = Path.Combine(_tempDir, ".env");
        File.WriteAllText(rootEnv, "ITSLEARNING_URL=https://sdu.itslearning.com\n");
        var nested = Path.Combine(_tempDir, "a", "b");
        Directory.CreateDirectory(nested);

        var resolved = AppConfig.ResolveEnvFilePath(startDirectory: nested);

        Assert.Equal(rootEnv, resolved);
    }
}
