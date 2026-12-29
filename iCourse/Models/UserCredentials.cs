// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using CommunityToolkit.Mvvm.ComponentModel;
using iCourse.Services;
using Newtonsoft.Json;
using System.IO;
using System.Text;
using System.Security.Cryptography;

namespace iCourse.Models;

public partial class UserCredentials(IAppPaths paths) : ObservableObject
{
    private static readonly object ProtectionLock = new();
    private string username = string.Empty;
    private string password = string.Empty;
    private string lastBatchId = string.Empty;
    private bool autoLogin;
    private bool autoSelectBatch;

    public string Username
    {
        get => username;
        set
        {
            if (SetProperty(ref username, value))
            {
                Save();
            }
        }
    }

    [JsonIgnore]
    public string Password
    {
        get => password;
        set
        {
            if (SetProperty(ref password, value))
            {
                Save();
            }
        }
    }

    public string LastBatchId
    {
        get => lastBatchId;
        set
        {
            if (SetProperty(ref lastBatchId, value))
            {
                Save();
            }
        }
    }

    public bool AutoLogin
    {
        get => autoLogin;
        set
        {
            if (SetProperty(ref autoLogin, value))
            {
                Save();
            }
        }
    }

    public bool AutoSelectBatch
    {
        get => autoSelectBatch;
        set
        {
            if (SetProperty(ref autoSelectBatch, value))
            {
                Save();
            }
        }
    }

    private void Save()
    {
        string? saved = null;
        if (AutoLogin && !string.IsNullOrEmpty(Password) && OperatingSystem.IsWindows())
        {
            try
            {
                lock (ProtectionLock)
                    saved = Convert.ToBase64String(ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(Password), null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException) { /* Keep the password in memory only. */ }
        }
        var json = JsonConvert.SerializeObject(new
        {
            Username, ProtectedPassword = saved, LastBatchId, AutoLogin = AutoLogin && saved != null, AutoSelectBatch
        }, Formatting.Indented);
        File.WriteAllText(paths.CredentialsFilePath, json, Encoding.UTF8);
    }

    public void Load()
    {
        if (!File.Exists(paths.CredentialsFilePath))
        {
            Save();
            return;
        }

        var context = File.ReadAllText(paths.CredentialsFilePath, Encoding.UTF8);
        var loaded = JsonConvert.DeserializeObject<UserCredentialsSnapshot>(context);
        if (loaded is null)
        {
            Save();
            return;
        }

        autoLogin = loaded.AutoLogin;
        username = loaded.Username ?? string.Empty;
        password = string.Empty;
        if (autoLogin && OperatingSystem.IsWindows() && loaded.ProtectedPassword is { Length: > 0 } saved)
        {
            try
            {
                lock (ProtectionLock)
                    password = Encoding.UTF8.GetString(ProtectedData.Unprotect(
                    Convert.FromBase64String(saved), null, DataProtectionScope.CurrentUser));
            }
            catch (Exception e) when (e is CryptographicException or FormatException) { autoLogin = false; }
        }
        lastBatchId = loaded.LastBatchId ?? string.Empty;
        autoSelectBatch = loaded.AutoSelectBatch;

        OnPropertyChanged(nameof(AutoLogin));
        OnPropertyChanged(nameof(Username));
        OnPropertyChanged(nameof(Password));
        OnPropertyChanged(nameof(LastBatchId));
        OnPropertyChanged(nameof(AutoSelectBatch));
    }

    private sealed class UserCredentialsSnapshot
    {
        public string? Username { get; set; }
        public string? ProtectedPassword { get; set; }
        public string? LastBatchId { get; set; }
        public bool AutoLogin { get; set; }
        public bool AutoSelectBatch { get; set; }
    }
}
