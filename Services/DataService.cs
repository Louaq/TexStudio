using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace TexStudio.Services;

public sealed class DataService
{
    private static readonly string[] Prefixes = { ScreenshotService.TempPrefix, ScreenshotService.ScreenshotPrefix };

    public static string TempDir => Path.GetTempPath();
    public static string DataDir => SettingsService.DataDir;
    public static string LogDir => Path.Combine(DataDir, "logs");

    private static System.Collections.Generic.IEnumerable<string> TempDirectories()
    {
        yield return TempDir;
        string? local = null;
        try { local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } catch { }
        if (!string.IsNullOrWhiteSpace(local))
        {
            var dir = Path.Combine(local, "TexStudio", "temp");
            if (!string.Equals(dir, TempDir, StringComparison.OrdinalIgnoreCase))
                yield return dir;
        }
        string? appTemp = null;
        try { appTemp = Path.Combine(AppContext.BaseDirectory, "temp"); } catch { }
        if (!string.IsNullOrWhiteSpace(appTemp) && !string.Equals(appTemp, TempDir, StringComparison.OrdinalIgnoreCase))
            yield return appTemp;
    }

    private static bool IsAppTempFile(string fileName)
    {
        return Prefixes.Any(p => fileName.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    public long GetCacheSize()
    {
        long total = 0;
        try
        {
            foreach (var dir in TempDirectories())
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    try
                    {
                        if (IsAppTempFile(Path.GetFileName(file)))
                            total += new FileInfo(file).Length;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return total;
    }

    public static string FormatSize(long bytes)
    {
        return (bytes / 1024.0 / 1024.0).ToString("0.00") + "MB";
    }

    public int CleanupTempFiles()
    {
        var count = 0;
        try
        {
            foreach (var dir in TempDirectories())
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir).ToList())
                {
                    try
                    {
                        if (!IsAppTempFile(Path.GetFileName(file))) continue;
                        File.Delete(file);
                        count++;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return count;
    }

    public async Task<(bool Success, string Message, string? FilePath)> BackupAsync(string zipPath, bool simple)
    {
        try
        {
            var dir = Path.GetDirectoryName(zipPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(zipPath)) File.Delete(zipPath);
            await using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Create);
            var count = 0;

            var config = SettingsService.ConfigPath;
            if (File.Exists(config))
            {
                archive.CreateEntryFromFile(config, "config.json");
                count++;
            }
            var history = Path.Combine(DataDir, "history.json");
            if (File.Exists(history))
            {
                archive.CreateEntryFromFile(history, "history.json");
                count++;
            }
            if (!simple)
            {
                foreach (var file in Directory.EnumerateFiles(TempDir).ToList())
                {
                    try
                    {
                        var name = Path.GetFileName(file);
                        if (!IsAppTempFile(name)) continue;
                        archive.CreateEntryFromFile(file, "temp/" + name);
                        count++;
                    }
                    catch { }
                }
            }
            Logger.Info($"备份完成，共 {count} 个文件: {zipPath}");
            return (true, $"备份成功（{count} 个文件）", zipPath);
        }
        catch (Exception ex)
        {
            Logger.Error("备份数据失败", ex);
            return (false, "备份失败: " + ex.Message, null);
        }
    }

    public async Task<(bool Success, string Message, int Count)> RestoreAsync(string zipPath)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read);
            var count = 0;

            foreach (var entry in archive.Entries)
            {
                var full = entry.FullName.Replace('\\', '/');
                if (full == "config.json" || full == "history.json")
                {
                    var dest = Path.Combine(DataDir, full);
                    await using var es = entry.Open();
                    await using var target = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
                    await es.CopyToAsync(target);
                    count++;
                }
                else if (full.StartsWith("temp/", StringComparison.Ordinal))
                {
                    var rest = full.Substring("temp/".Length);
                    if (rest.Length == 0 || rest.Contains('/')) continue;
                    var name = Path.GetFileName(rest);
                    if (!string.Equals(name, rest, StringComparison.Ordinal) || !IsAppTempFile(name)) continue;
                    var dest = Path.Combine(TempDir, name);
                    await using var es = entry.Open();
                    await using var target = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
                    await es.CopyToAsync(target);
                    count++;
                }
            }

            Logger.Info($"数据恢复完成，共恢复 {count} 个文件");
            return (true, $"成功恢复 {count} 个文件", count);
        }
        catch (Exception ex)
        {
            Logger.Error("恢复数据失败", ex);
            return (false, "恢复失败: " + ex.Message, 0);
        }
    }

    public void ResetAllData()
    {
        try
        {
            if (File.Exists(SettingsService.ConfigPath)) File.Delete(SettingsService.ConfigPath);
            var history = Path.Combine(DataDir, "history.json");
            if (File.Exists(history)) File.Delete(history);
            if (Directory.Exists(LogDir)) Directory.Delete(LogDir, true);
        }
        catch (Exception ex)
        {
            Logger.Error("重置数据失败", ex);
        }
        CleanupTempFiles();
    }
}
