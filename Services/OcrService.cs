using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TexStudio.Models;

namespace TexStudio.Services;

public sealed class OcrService
{
    private const int OcrImageMaxEdge = 1280;
    private const int OcrJpegQuality = 85;
    private const string TempPrefix = "simpletex-";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    public static string TempDir => Path.GetTempPath();

    public async Task<SimpletexResponse> RecognizeAsync(string imagePath, ApiConfig config, CancellationToken ct)
    {
        if (!SettingsService.ValidateApiConfig(config))
        {
            return new SimpletexResponse
            {
                Status = false,
                Message = "请先在设置中配置API密钥",
                ErrorCode = "NO_API_CONFIG",
                Res = new SimpletexRes { Latex = "", Conf = 0 },
                RequestId = "",
            };
        }

        if (!File.Exists(imagePath))
        {
            return new SimpletexResponse
            {
                Status = false,
                Message = "图片文件不存在",
                Res = new SimpletexRes { Latex = "", Conf = 0 },
                RequestId = "",
            };
        }

        var endpoint = string.IsNullOrWhiteSpace(config.Endpoint)
            ? "https://server.simpletex.cn/api/latex_ocr"
            : config.Endpoint;

        var tempFile = PrepareUploadFile(imagePath);
        try
        {
            const int maxRetries = 2;
            for (var attempt = 0; ; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var header = BuildSignedHeaders(config);
                    using var form = new MultipartFormDataContent();
                    var fileBytes = await File.ReadAllBytesAsync(tempFile, ct);
                    var fileContent = new ByteArrayContent(fileBytes);
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                    form.Add(fileContent, "file", Path.GetFileName(tempFile));

                    using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = form };
                    foreach (var kv in header)
                        request.Headers.TryAddWithoutValidation(kv.Key, kv.Value);

                    using var response = await Http.SendAsync(request, ct);
                    var body = await response.Content.ReadAsStringAsync(ct);

                    if ((int)response.StatusCode == 429 && attempt < maxRetries)
                    {
                        Logger.Info("遇到429错误，等待后重试");
                        await Task.Delay(1000, ct);
                        continue;
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        var statusCode = (int)response.StatusCode;
                        return new SimpletexResponse
                        {
                            Status = false,
                            Message = statusCode == 402
                                ? "SimpleTex API 识别额度已用完或账户余额不足（HTTP 402）。请检查资源包及账户余额后重试。"
                                : TryGetMessage(body) ?? $"网络请求失败 ({statusCode})",
                            ErrorCode = statusCode == 402 ? "resource_no_valid" : null,
                            Res = new SimpletexRes { Latex = "", Conf = 0 },
                            RequestId = "",
                        };
                    }

                    var parsed = JsonSerializer.Deserialize<SimpletexResponse>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (parsed == null)
                    {
                        return new SimpletexResponse
                        {
                            Status = false,
                            Message = "识别服务返回内容为空",
                            Res = new SimpletexRes { Latex = "", Conf = 0 },
                            RequestId = "",
                        };
                    }
                    parsed.Res ??= new SimpletexRes();
                    return parsed;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (TaskCanceledException)
                {
                    return new SimpletexResponse
                    {
                        Status = false,
                        Message = "连接超时，请检查网络后重试",
                        Res = new SimpletexRes { Latex = "", Conf = 0 },
                        RequestId = "",
                    };
                }
                catch (HttpRequestException ex)
                {
                    return new SimpletexResponse
                    {
                        Status = false,
                        Message = ex.Message,
                        Res = new SimpletexRes { Latex = "", Conf = 0 },
                        RequestId = "",
                    };
                }
            }
        }
        finally
        {
            TryDelete(tempFile);
        }
    }

    private static string? TryGetMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m)) return m.GetString();
        }
        catch { }
        return null;
    }

    private static string PrepareUploadFile(string imagePath)
    {
        var target = Path.Combine(TempDir, TempPrefix + "ocr-" + DateTimeOffset.Now.ToUnixTimeMilliseconds() + ".jpg");
        try
        {
            using var src = Image.FromFile(imagePath);
            try
            {
                if (src.PropertyIdList.Contains(0x0112))
                {
                    var prop = src.GetPropertyItem(0x0112);
                    if (prop.Value != null && prop.Value.Length >= 2)
                    {
                        var orientation = BitConverter.ToUInt16(prop.Value, 0);
                        switch (orientation)
                        {
                            case 2: src.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                            case 3: src.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                            case 4: src.RotateFlip(RotateFlipType.Rotate180FlipX); break;
                            case 5: src.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                            case 6: src.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                            case 7: src.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                            case 8: src.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
                        }
                    }
                }
            }
            catch { }

            var w = src.Width;
            var h = src.Height;
            var scale = Math.Min(1.0, (double)OcrImageMaxEdge / Math.Max(w, h));
            var nw = Math.Max(1, (int)Math.Round(w * scale));
            var nh = Math.Max(1, (int)Math.Round(h * scale));
            using var bmp = new Bitmap(nw, nh);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, 0, 0, nw, nh);
            }

            var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
            if (codec != null)
            {
                var pars = new EncoderParameters(1);
                pars.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)OcrJpegQuality);
                bmp.Save(target, codec, pars);
            }
            else
            {
                bmp.Save(target, ImageFormat.Jpeg);
            }
            return target;
        }
        catch (Exception ex)
        {
            Logger.Warn("OCR 图像预处理失败，使用原文件上传: " + ex.Message);
            TryDelete(target);
            return imagePath;
        }
    }

    public static Dictionary<string, string> BuildSignedHeaders(ApiConfig config)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var randomStr = RandomString(16);
        var header = new Dictionary<string, string>
        {
            ["timestamp"] = timestamp,
            ["random-str"] = randomStr,
            ["app-id"] = config.AppId,
        };

        var parts = new List<string>
        {
            "app-id=" + header["app-id"],
            "random-str=" + header["random-str"],
            "timestamp=" + header["timestamp"],
            "secret=" + config.AppSecret,
        };
        var preSign = string.Join("&", parts);
        using var md5 = MD5.Create();
        var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(preSign));
        header["sign"] = Convert.ToHexString(hash).ToLowerInvariant();
        return header;
    }

    private static string RandomString(int length)
    {
        const string chars = "AaBbCcDdEeFfGgHhIiJjKkLlMmNnOoPpQqRrSsTtUuVvWwXxYyZz0123456789";
        var sb = new StringBuilder(length);
        for (var i = 0; i < length; i++)
            sb.Append(chars[Random.Shared.Next(chars.Length)]);
        return sb.ToString();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (path.StartsWith(Path.Combine(TempDir, TempPrefix), StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }
}
