using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Infrastructure.Updates;

public sealed class GitHubUpdateService : IUpdateService
{
    private const string LatestReleaseApi = "https://api.github.com/repos/En-Dhiaa/NEXUS-CLEAN/releases/latest";
    private readonly IStartupManagerService _signatureChecker;
    private readonly HttpClient _http;

    public string CurrentVersion { get; }

    public GitHubUpdateService(IStartupManagerService signatureChecker)
    {
        _signatureChecker = signatureChecker;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("NexusClean/1.0.0 (+https://github.com/En-Dhiaa/NEXUS-CLEAN)");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        CurrentVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    public async Task<UpdateInfo> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        var info = new UpdateInfo { CurrentVersion = CurrentVersion };
        try
        {
            using var resp = await _http.GetAsync(LatestReleaseApi, ct);
            if (!resp.IsSuccessStatusCode)
            {
                info.ErrorMessage = $"GitHub API returned {(int)resp.StatusCode} ({resp.ReasonPhrase}).";
                return info;
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var latest = tag.TrimStart('v', 'V');
            info.LatestVersion = string.IsNullOrWhiteSpace(latest) ? CurrentVersion : latest;
            info.ReleaseName = root.TryGetProperty("name", out var n) ? n.GetString() ?? tag : tag;
            info.ReleaseUrl = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? info.ReleaseUrl : info.ReleaseUrl;
            info.ReleaseNotes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            if (root.TryGetProperty("published_at", out var pa) && DateTimeOffset.TryParse(pa.GetString(), out var dt))
                info.PublishedAt = dt;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                    var dl = a.TryGetProperty("browser_download_url", out var au) ? au.GetString() ?? "" : "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                    {
                        info.InstallerFileName = name;
                        info.InstallerDownloadUrl = dl;
                    }
                    else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        info.ChecksumAssetUrl = dl;
                    }
                }
            }

            info.IsUpdateAvailable = IsNewerVersion(info.LatestVersion, CurrentVersion);
            return info;
        }
        catch (Exception ex)
        {
            info.ErrorMessage = $"Unable to check for updates: {ex.Message}";
            return info;
        }
    }

    public async Task<UpdateDownloadResult> DownloadAndVerifyUpdateAsync(
        UpdateInfo updateInfo,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(updateInfo.InstallerDownloadUrl) || string.IsNullOrWhiteSpace(updateInfo.ChecksumAssetUrl))
        {
            return new UpdateDownloadResult
            {
                Succeeded = false,
                Message = "Release does not include both installer executable and SHA256SUMS.txt verification file."
            };
        }

        AppPaths.EnsureAllDirectories();
        var fileName = string.IsNullOrWhiteSpace(updateInfo.InstallerFileName)
            ? "NEXUS-CLEAN-Setup-x64.exe"
            : Path.GetFileName(updateInfo.InstallerFileName);
        var targetPath = Path.Combine(AppPaths.UpdatesDir, fileName);

        try
        {
            // 1. Download SHA256SUMS.txt
            var sumsText = await _http.GetStringAsync(updateInfo.ChecksumAssetUrl, ct);
            var expectedHash = ParseChecksumForFile(sumsText, fileName);
            if (string.IsNullOrWhiteSpace(expectedHash))
            {
                return new UpdateDownloadResult
                {
                    Succeeded = false,
                    Message = $"Checksum entry for '{fileName}' was not found in SHA256SUMS.txt. Installation blocked."
                };
            }

            // 2. Download installer with progress
            using var resp = await _http.GetAsync(updateInfo.InstallerDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            var totalBytes = resp.Content.Headers.ContentLength ?? -1L;

            await using (var remote = await resp.Content.ReadAsStreamAsync(ct))
            await using (var local = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[65536];
                long downloaded = 0;
                int read;
                while ((read = await remote.ReadAsync(buffer, ct)) > 0)
                {
                    await local.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;
                    if (totalBytes > 0) progress?.Report(downloaded * 100.0 / totalBytes);
                }
            }

            // 3. Verify SHA-256 strictly
            var actualHash = await HashHelper.ComputeSha256Async(targetPath, ct);
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(targetPath);
                return new UpdateDownloadResult
                {
                    Succeeded = false,
                    ComputedSha256 = actualHash,
                    ExpectedSha256 = expectedHash,
                    ChecksumVerified = false,
                    Message = "SHA-256 checksum mismatch! Downloaded file was deleted for safety."
                };
            }

            // 4. Inspect Authenticode signature honestly
            var sigStatus = _signatureChecker.VerifyDigitalSignature(targetPath, out var issuer);
            var isSigned = sigStatus == SignatureStatus.Valid;

            return new UpdateDownloadResult
            {
                Succeeded = true,
                LocalFilePath = targetPath,
                ComputedSha256 = actualHash,
                ExpectedSha256 = expectedHash,
                ChecksumVerified = true,
                IsAuthenticodeSigned = isSigned,
                SignatureSummary = isSigned
                    ? $"Digitally signed by {issuer}"
                    : "Unsigned community release — verify checksum and review SmartScreen notice before running.",
                Message = "Update downloaded and SHA-256 verified."
            };
        }
        catch (Exception ex)
        {
            return new UpdateDownloadResult
            {
                Succeeded = false,
                Message = $"Update download failed: {ex.Message}"
            };
        }
    }

    private static string? ParseChecksumForFile(string sumsContent, string fileName)
    {
        foreach (var line in sumsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[^1].TrimStart('*').Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return parts[0].Trim().ToLowerInvariant();
        }
        return null;
    }

    public static bool IsNewerVersion(string candidate, string current)
    {
        if (Version.TryParse(Normalize(candidate), out var c) && Version.TryParse(Normalize(current), out var cur))
            return c > cur;
        return false;
    }

    private static string Normalize(string v)
    {
        var clean = v.Trim().TrimStart('v', 'V').Split('-')[0];
        return clean.Count(c => c == '.') == 1 ? clean + ".0" : clean;
    }
}
