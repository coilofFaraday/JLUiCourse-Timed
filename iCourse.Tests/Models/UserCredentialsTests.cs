// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using iCourse.Models;
using iCourse.Tests.Fakes;

namespace iCourse.Tests.Models;

public sealed class UserCredentialsTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsSettingsAndNeverStoresPlaintext()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        var paths = new FakeAppPaths(root);
        var credentials = new UserCredentials(paths)
        {
            Username = "u",
            Password = "testing-secret-748",
            LastBatchId = "b",
            AutoLogin = true,
            AutoSelectBatch = true
        };

        var loaded = new UserCredentials(paths);
        loaded.Load();

        Assert.Equal("u", loaded.Username);
        string saved = File.ReadAllText(paths.CredentialsFilePath);
        Assert.DoesNotContain("testing-secret-748", saved);
        bool canProtect = false;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                System.Security.Cryptography.ProtectedData.Protect([1], null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser);
                canProtect = true;
            }
            catch (System.Security.Cryptography.CryptographicException) { }
        }
        Assert.Equal(canProtect ? "testing-secret-748" : "", loaded.Password);
        Assert.Equal("b", loaded.LastBatchId);
        Assert.Equal(canProtect, loaded.AutoLogin);
        Assert.True(loaded.AutoSelectBatch);
    }
}
