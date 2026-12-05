using ItslearningDownloader.Auth;
using ItslearningDownloader.Configuration;

namespace ItslearningDownloader.Tests;

[Collection("EnvironmentVariables")]
public sealed class AuthServiceTests : IDisposable
{
    private readonly string _tempDir;

    public AuthServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"itslearning-auth-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("https://sdu.itslearning.com/", false)]
    [InlineData("https://sdu.itslearning.com/Index.aspx", false)]
    [InlineData("https://sdu.itslearning.com/elogin/autologin.aspx?id=1", false)]
    [InlineData("https://sdu.itslearning.com/login", false)]
    [InlineData("https://sdu.itslearning.com/saml/acs", false)]
    [InlineData("https://wayf.wayf.dk/module.php", false)]
    [InlineData("https://login.microsoftonline.com/common/oauth2/authorize", false)]
    [InlineData("not-a-url", false)]
    [InlineData("", false)]
    [InlineData("https://sdu.itslearning.com/main.aspx", true)]
    [InlineData("https://sdu.itslearning.com/main.aspx?TextURL=CourseCards", true)]
    [InlineData("https://SDU.ITSLEARNING.COM/DashboardMenu.aspx", true)]
    [InlineData("https://sdu.itslearning.com/v1/dashboard", true)]
    [InlineData("http://sdu.itslearning.com/main.aspx", false)]
    [InlineData("https://sdu.itslearning.com:8443/main.aspx", false)]
    [InlineData("https://sdu.itslearning.com/Default.aspx", false)]
    [InlineData("https://sdu.itslearning.com/SessionExpired.aspx", false)]
    [InlineData("https://sdu.itslearning.com/AccessDenied.aspx", false)]
    [InlineData("https://sdu.itslearning.com/CookieCheck.aspx", false)]
    [InlineData("https://sdu.itslearning.com/auth/callback", false)]
    public void IsDashboardUrl_IdentifiesAuthenticatedDashboardUrls(string candidateUrl, bool expected)
    {
        var baseUrl = new Uri("https://sdu.itslearning.com");

        var actual = AuthService.IsDashboardUrl(baseUrl, candidateUrl);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Constructor_ValidatesArguments()
    {
        var authPath = Path.Combine(_tempDir, "auth.json");

        Assert.Throws<ArgumentException>(() => new AuthService("not-a-url", authPath));
        Assert.Throws<ArgumentException>(() => new AuthService("ftp://example.com", authPath));
        Assert.Throws<ArgumentException>(() => new AuthService("https://sdu.itslearning.com", "   "));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AuthService("https://sdu.itslearning.com", authPath, TimeSpan.Zero));
    }

    [Fact]
    public void ResolveDefaultAuthFilePath_ResolvesBesideNearestEnvFile()
    {
        var envPath = Path.Combine(_tempDir, ".env");
        File.WriteAllText(envPath, "ITSLEARNING_URL=https://sdu.itslearning.com\n");
        var nestedDir = Path.Combine(_tempDir, "src", "ItslearningDownloader", "bin", "Debug");
        Directory.CreateDirectory(nestedDir);

        var resolved = AppConfig.ResolveDefaultAuthFilePath(startDirectory: nestedDir);

        Assert.Equal(Path.Combine(_tempDir, "auth.json"), resolved);
    }

    [Fact]
    public void ResolveDefaultAuthFilePath_FallsBackToStartDirectory_WhenNoEnvExists()
    {
        var isolatedDir = Path.Combine(_tempDir, "no-env");
        Directory.CreateDirectory(isolatedDir);

        var resolved = AppConfig.ResolveDefaultAuthFilePath(startDirectory: isolatedDir);

        Assert.Equal(Path.Combine(isolatedDir, "auth.json"), resolved);
    }

    [Fact]
    public void LoadItslearningUrl_LoadsValidUrlFromEnvFile_AndRejectsMalformedUrl()
    {
        var originalValue = Environment.GetEnvironmentVariable("ITSLEARNING_URL");
        try
        {
            var validEnvPath = Path.Combine(_tempDir, ".env.valid");
            File.WriteAllText(validEnvPath, "ITSLEARNING_URL=https://sdu.itslearning.com\n");

            Environment.SetEnvironmentVariable("ITSLEARNING_URL", null);
            var loaded = AppConfig.LoadItslearningUrl(validEnvPath);
            Assert.Equal("https://sdu.itslearning.com", loaded);

            var invalidEnvPath = Path.Combine(_tempDir, ".env.invalid");
            File.WriteAllText(invalidEnvPath, "ITSLEARNING_URL=not-a-valid-url\n");

            Environment.SetEnvironmentVariable("ITSLEARNING_URL", null);
            Assert.Throws<InvalidOperationException>(() => AppConfig.LoadItslearningUrl(invalidEnvPath));
        }
        finally
        {
            Environment.SetEnvironmentVariable("ITSLEARNING_URL", originalValue);
        }
    }

    [Fact]
    public void IsValidStorageStateFile_ValidatesExistenceAndJsonObjectStructure()
    {
        var missing = Path.Combine(_tempDir, "missing.json");
        Assert.False(AuthService.IsValidStorageStateFile(missing));

        var empty = Path.Combine(_tempDir, "empty.json");
        File.WriteAllText(empty, string.Empty);
        Assert.False(AuthService.IsValidStorageStateFile(empty));

        var malformed = Path.Combine(_tempDir, "malformed.json");
        File.WriteAllText(malformed, "{not-json");
        Assert.False(AuthService.IsValidStorageStateFile(malformed));

        var nonObject = Path.Combine(_tempDir, "array.json");
        File.WriteAllText(nonObject, "[]");
        Assert.False(AuthService.IsValidStorageStateFile(nonObject));

        var valid = Path.Combine(_tempDir, "auth.json");
        File.WriteAllText(valid, """{"cookies":[],"origins":[]}""");
        Assert.True(AuthService.IsValidStorageStateFile(valid));
    }
}
