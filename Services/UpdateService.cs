using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TexStudio.Models;

namespace TexStudio.Services;

public sealed class UpdateService
{
    private const string ReleasesApi = "https://api.github.com/repos/Louaq/TexStudio/releases?per_page=30";
    private const string WinUiAssetPrefix = "TexStudio-WinUI-";
    private readonly HttpClient _http = new();

    public UpdateService()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("TexStudio-WinUI/1.0");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(4, 9, 3);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public async Task<(bool HasUpdate, UpdateRelease? Release, string Message)> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(ReleasesApi, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode == 403 || (int)response.StatusCode == 429)
                    return (false, null, "GitHub API 限流，请稍后再试");
                return (false, null, $"检查更新失败 ({(int)response.StatusCode})");
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return (false, null, "GitHub 返回的 Release 数据格式无效");

            UpdateRelease? best = null;
            Version? bestVersion = null;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.TryGetProperty("draft", out var draftEl) && draftEl.GetBoolean()) continue;
                if (item.TryGetProperty("prerelease", out var preEl) && preEl.GetBoolean()) continue;

                var tag = item.TryGetProperty("tag_name", out var te) ? te.GetString() ?? "" : "";
                var name = item.TryGetProperty("name", out var ne) ? ne.GetString() ?? "" : "";
                var htmlUrl = item.TryGetProperty("html_url", out var he) ? he.GetString() ?? "" : "";
                var notes = item.TryGetProperty("body", out var be) ? be.GetString() ?? "" : "";
                var versionText = tag.TrimStart('v', 'V');
                if (!Version.TryParse(versionText, out var ver)) continue;
                ver = new Version(ver.Major, ver.Minor, Math.Max(0, ver.Build));

                var release = new UpdateRelease
                {
                    Tag = tag,
                    Version = ver.ToString(),
                    ReleaseUrl = "https://github.com/Louaq/TexStudio/releases",
                    HtmlUrl = htmlUrl,
                    Notes = notes,
                };

                var hasWinUiAsset = false;
                if (item.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in assets.EnumerateArray())
                    {
                        var assetName = a.TryGetProperty("name", out var ane) ? ane.GetString() ?? "" : "";
                        var assetUrl = a.TryGetProperty("browser_download_url", out var aue) ? aue.GetString() ?? "" : "";
                        var assetSize = a.TryGetProperty("size", out var ase) && ase.TryGetInt64(out var s) ? s : 0;
                        release.Assets.Add(new UpdateAsset { Name = assetName, Url = assetUrl, Size = assetSize });
                        if (assetName.StartsWith(WinUiAssetPrefix, StringComparison.OrdinalIgnoreCase))
                            hasWinUiAsset = true;
                    }
                }

                var isWinUiRelease = hasWinUiAsset
                    || name.Contains("WinUI", StringComparison.OrdinalIgnoreCase)
                    || notes.Contains("WinUI", StringComparison.OrdinalIgnoreCase);
                if (!isWinUiRelease) continue;

                if (bestVersion == null || ver > bestVersion)
                {
                    bestVersion = ver;
                    best = release;
                }
            }

            if (best == null || bestVersion == null)
                return (false, null, $"当前已是最新版本（当前版本 v{CurrentVersion}）");

            if (bestVersion <= CurrentVersion)
                return (false, best, $"当前已是最新版本（当前版本 v{CurrentVersion}）");

            return (true, best, "发现新版本 " + bestVersion);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error("检查更新失败", ex);
            return (false, null, "检查更新失败，请检查网络连接");
        }
    }

    public static UpdateAsset? PickInstallerAsset(UpdateRelease release)
    {
        var assets = release.Assets.Where(a => !string.IsNullOrWhiteSpace(a.Url)).ToList();
        var winUiAssets = assets.Where(a => a.Name.StartsWith(WinUiAssetPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
        var pool = winUiAssets.Count > 0 ? winUiAssets : assets;
        var exe = pool.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                                           a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase));
        exe ??= pool.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        exe ??= pool.FirstOrDefault(a => a.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
        exe ??= pool.FirstOrDefault(a => a.Name.EndsWith(".msixbundle", StringComparison.OrdinalIgnoreCase) ||
                                         a.Name.EndsWith(".msix", StringComparison.OrdinalIgnoreCase));
        return exe;
    }

    public async Task DownloadAsync(string url, string destPath, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? -1;
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;
            if (total > 0) progress?.Report(Math.Min(1.0, (double)readTotal / total));
        }
    }
}
