using ItslearningDownloader.Configuration;

namespace ItslearningDownloader.Tests;

[CollectionDefinition("EnvironmentVariables", DisableParallelization = true)]
public sealed class EnvironmentVariablesCollection;

[Collection("EnvironmentVariables")]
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

    [Fact]
    public void LoadOrDefault_PrefersEnvironmentVariablesOverEnvFile()
    {
        var envPath = Path.Combine(_tempDir, ".env");
        File.WriteAllText(envPath, "ITSLEARNING_URL=https://file.itslearning.com\nOBSIDIAN_VAULT_PATH=/file/vault\n");

        Environment.SetEnvironmentVariable("ITSLEARNING_URL", "https://env.itslearning.com");
        Environment.SetEnvironmentVariable("OBSIDIAN_VAULT_PATH", "/env/vault");

        var loaded = AppConfig.LoadOrDefault(envFilePath: envPath);

        Assert.Equal("https://env.itslearning.com", loaded.ItslearningUrl);
        Assert.Equal("/env/vault", loaded.ObsidianVaultPath);
    }

    [Fact]
    public void LoadItslearningUrl_DoesNotTraverseParentDirectories_WhenExplicitEnvPathDoesNotExist()
    {
        var parentEnv = Path.Combine(_tempDir, ".env");
        File.WriteAllText(parentEnv, "ITSLEARNING_URL=https://parent.itslearning.com\n");

        var missingExplicitEnv = Path.Combine(_tempDir, "sub", "missing.env");
        Environment.SetEnvironmentVariable("ITSLEARNING_URL", null);

        Assert.Throws<InvalidOperationException>(() => AppConfig.LoadItslearningUrl(missingExplicitEnv));
    }

    [Fact]
    public void SaveToEnvFile_StripsNewlinesToPreventInjection()
    {
        var envPath = Path.Combine(_tempDir, ".env");

        AppConfig.SaveToEnvFile(
            "https://sdu.itslearning.com\nEVIL_KEY=injected",
            "/tmp/vault\r\nOTHER=bad",
            envFilePath: envPath);

        var lines = File.ReadAllLines(envPath);
        Assert.Equal(2, lines.Length);
        Assert.DoesNotContain(lines, line => line.StartsWith("EVIL_KEY=", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("OTHER=", StringComparison.Ordinal));
    }

    [Fact]
    public void ResolveDefaultAuthFilePath_HandlesRootEnvFilePathWithoutThrowing()
    {
        var rootPath = Path.GetPathRoot(Path.GetTempPath())!;
        var resolved = AppConfig.ResolveDefaultAuthFilePath(envFilePath: rootPath);

        Assert.Equal(Path.Combine(rootPath, "auth.json"), resolved);
    }
}
