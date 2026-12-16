using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TexStudio.Models;

public sealed class HistoryItem
{
    public string Date { get; set; } = "";
    public string Latex { get; set; } = "";
}

public sealed class ApiConfig
{
    public string AppId { get; set; } = "";
    public string AppSecret { get; set; } = "";
    public string Endpoint { get; set; } = "https://server.simpletex.cn/api/latex_ocr";
}

public sealed class ShortcutConfig
{
    public string Capture { get; set; } = "Alt+A";
    public string Upload { get; set; } = "Alt+S";
}

public sealed class SidebarItem
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Icon { get; set; } = "";
    public bool Visible { get; set; } = true;
    public int Order { get; set; }
    public string Type { get; set; } = "view";
}

public sealed class SidebarConfig
{
    public List<SidebarItem> Items { get; set; } = new();
}

public sealed class AppSettings
{
    public ApiConfig ApiConfig { get; set; } = new();
    public ShortcutConfig Shortcuts { get; set; } = new();
    public List<HistoryItem> History { get; set; } = new();
    public string Theme { get; set; } = "formal";
    public string ThemeMode { get; set; } = "light";
    public SidebarConfig SidebarConfig { get; set; } = new();
    public bool MinimizeToTray { get; set; } = true;
}

public sealed class SimpletexRes
{
    [JsonPropertyName("latex")] public string Latex { get; set; } = "";
    [JsonPropertyName("conf")] public double? Conf { get; set; }
}

public sealed class SimpletexResponse
{
    [JsonPropertyName("status")] public bool Status { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("error_code")] public string? ErrorCode { get; set; }
    [JsonPropertyName("request_id")] public string? RequestId { get; set; }
    [JsonPropertyName("res")] public SimpletexRes? Res { get; set; }
}

public sealed class UpdateRelease
{
    public string Tag { get; set; } = "";
    public string Version { get; set; } = "";
    public string ReleaseUrl { get; set; } = "";
    public string HtmlUrl { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<UpdateAsset> Assets { get; set; } = new();
}

public sealed class UpdateAsset
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
}
