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
    private const string ReleasesApi = "https://api.github.com/repos/Louaq/TexStudio/releases/latest";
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
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var te) ? te.GetString() ?? "" : "";
            var htmlUrl = root.TryGetProperty("html_url", out var he) ? he.GetString() ?? "" : "";
            var notes = root.TryGetProperty("body", out var be) ? be.GetString() ?? "" : "";
            var versionText = tag.TrimStart('v', 'V');
            if (!Version.TryParse(versionText, out var remote))
                return (false, null, "无法解析最新版本号");

            var release = new UpdateRelease
            {
                Tag = tag,
                Version = remote.ToString(),
                ReleaseUrl = "https://github.com/Louaq/TexStudio/releases",
                HtmlUrl = htmlUrl,
                Notes = notes,
            };
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    release.Assets.Add(new UpdateAsset
                    {
                        Name = a.TryGetProperty("name", out var ne) ? ne.GetString() ?? "" : "",
                        Url = a.TryGetProperty("browser_download_url", out var ue) ? ue.GetString() ?? "" : "",
                        Size = a.TryGetProperty("size", out var se) && se.TryGetInt64(out var s) ? s : 0,
                    });
                }
            }

            if (remote <= CurrentVersion)
                return (false, release, "当前已是最新版本");

            return (true, release, "发现新版本 " + remote);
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
        var exe = assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                                             a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase));
        exe ??= assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        exe ??= assets.FirstOrDefault(a => a.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
        exe ??= assets.FirstOrDefault(a => a.Name.EndsWith(".msixbundle", StringComparison.OrdinalIgnoreCase) ||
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
