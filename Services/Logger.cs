using System;
using System.IO;
using System.Text;

namespace TexStudio.Services;

public static class Logger
{
    private static readonly object Sync = new();
    private static readonly string LogDir = Path.Combine(SettingsService.DataDir, "logs");
    private static readonly string LogFile = Path.Combine(LogDir, "app.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    public static void Error(string message, Exception ex) => Write("ERROR", message + " :: " + ex);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogDir);
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 2 * 1024 * 1024)
                {
                    var old = LogFile + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(LogFile, old);
                }
                File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + message + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch
        {
            // 日志失败不应影响主流程
        }
    }
}
