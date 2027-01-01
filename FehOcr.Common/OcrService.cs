using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Text;
using System.Threading.Tasks;
using Tesseract;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using System.Linq;
using SnippingToolOcr;

namespace FehDialogExtractor.Sevices
{
    public enum OcrMethod
    {
        Tesseract = 0,
        WinRT = 1,
        AzureVision = 2,
        SnippingToolOcr = 3
    }

        

    public class OcrSettings
    {
        public OcrMethod Method { get; set; } = OcrMethod.WinRT;
        public string? TessDataPath { get; set; }
        public string? AzureVisionEndPoint { get; set; }
        public string? AzureVisionApiKey { get; set; }
        public bool IsPreprocessImageEnabled { get; set; } = false;
    }

    public partial class OcrService
    {
        private const byte OcrNoiseBrightnessThreshold = 48;

        // Top-level dispatch (path-based)
        public string ExtractTextFromImage(string imagePath, OcrMethod method, OcrSettings setting)
        {
            if (string.IsNullOrEmpty(imagePath)) throw new ArgumentNullException(nameof(imagePath));
            if (!File.Exists(imagePath)) throw new FileNotFoundException("Image not found", imagePath);

            var preprocessedImagePath = setting.IsPreprocessImageEnabled ? CreatePreprocessedImageForOcr(imagePath) : imagePath;
            try
            {
                return method switch
                {
                    OcrMethod.Tesseract => ExtractTextFromImageTesseract(preprocessedImagePath, setting.TessDataPath),
                    OcrMethod.WinRT => ExtractTextFromImageWinRT(preprocessedImagePath),
                    OcrMethod.AzureVision => ExtractTextFromImageAzureVision(preprocessedImagePath, setting.AzureVisionEndPoint ?? throw new ArgumentNullException(nameof(setting.AzureVisionEndPoint)), setting.AzureVisionApiKey ?? throw new ArgumentNullException(nameof(setting.AzureVisionApiKey))).GetAwaiter().GetResult(),
                    OcrMethod.SnippingToolOcr => ExtractTextFromImageSnippingToolOcr(preprocessedImagePath),
                    _ => throw new ArgumentOutOfRangeException(nameof(method), "Unsupported OCR method")
                };
            }
            finally
            {
                try
                {
                    if (setting.IsPreprocessImageEnabled && File.Exists(preprocessedImagePath))
                    {
                        File.Delete(preprocessedImagePath);
                    }
                }
                catch
                {
                }
            }
        }

        // Top-level dispatch (stream-based)
        public string ExtractTextFromImage(Stream imageStream, OcrMethod method, OcrSettings setting)
        {
            if (imageStream == null) throw new ArgumentNullException(nameof(imageStream));

            return method switch
            {
                OcrMethod.Tesseract => ExtractTextFromImageTesseract(imageStream, setting.TessDataPath),
                OcrMethod.WinRT => ExtractTextFromImageWinRT(imageStream),
                OcrMethod.AzureVision => ExtractTextFromImageAzureVision(imageStream, setting.AzureVisionEndPoint ?? throw new ArgumentNullException(nameof(setting.AzureVisionEndPoint)), setting.AzureVisionApiKey ?? throw new ArgumentNullException(nameof(setting.AzureVisionApiKey))).GetAwaiter().GetResult(),
                OcrMethod.SnippingToolOcr => ExtractTextFromImageSnippingToolOcr(imageStream),
                _ => throw new ArgumentOutOfRangeException(nameof(method), "Unsupported OCR method")
            };
        }

        // -------------------- Azure Vision --------------------
        public async Task<string> ExtractTextFromImageAzureVision(string imagePath, string azureVisionEndPoint, string azureVisionApiKey)
        {
            byte[] imageBytes = await File.ReadAllBytesAsync(imagePath);
            using var content = new ByteArrayContent(imageBytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            var result = await SendAzureVisionReadAsync(content, azureVisionEndPoint, azureVisionApiKey);
            return ParseAzureVisionResult(result);
        }

        public async Task<string> ExtractTextFromImageAzureVision(Stream imageStream, string azureVisionEndPoint, string azureVisionApiKey)
        {
            if (imageStream == null) throw new ArgumentNullException(nameof(imageStream));
            if (imageStream.CanSeek) imageStream.Position = 0;

            using var content = new StreamContent(imageStream);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            var result = await SendAzureVisionReadAsync(content, azureVisionEndPoint, azureVisionApiKey);
            return ParseAzureVisionResult(result);
        }

        private async Task<string> SendAzureVisionReadAsync(HttpContent content, string azureVisionEndPoint, string azureVisionApiKey)
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("Ocp-Apim-Subscription-Key", azureVisionApiKey);

            var uri = $"{azureVisionEndPoint}vision/v3.2/read/analyze?language=ja&readingOrder=basic";

            var response = await client.PostAsync(uri, content);
            response.EnsureSuccessStatusCode();

            var operationLocation = response.Headers.GetValues("Operation-Location").FirstOrDefault();
            if (string.IsNullOrEmpty(operationLocation))
                throw new InvalidOperationException("Azure Vision did not return Operation-Location header.");

            string result;
            while (true)
            {
                await Task.Delay(1000);
                var resultResponse = await client.GetAsync(operationLocation);
                result = await resultResponse.Content.ReadAsStringAsync();
                if (result.Contains("\"status\":\"succeeded\"") || result.Contains("\"status\":\"failed\""))
                    break;
            }

            return result;
        }

        private static string ParseAzureVisionResult(string result)
        {
            try
            {
                using var doc = JsonDocument.Parse(result);
                var root = doc.RootElement;
                var sb = new StringBuilder();

                if (root.TryGetProperty("analyzeResult", out var analyze) &&
                    analyze.TryGetProperty("readResults", out var readResults) &&
                    readResults.ValueKind == JsonValueKind.Array)
                {
                    foreach (var page in readResults.EnumerateArray())
                    {
                        if (page.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var line in lines.EnumerateArray())
                            {
                                if (line.TryGetProperty("text", out var textEl))
                                {
                                    var txt = textEl.GetString() ?? string.Empty;
                                    if (sb.Length > 0) sb.AppendLine();
                                    sb.Append(txt);
                                }
                            }
                        }
                    }
                }

                return sb.ToString();
            }
            catch (JsonException)
            {
                return result;
            }
        }

        // -------------------- SnippingToolOcr --------------------
        public string ExtractTextFromImageSnippingToolOcr(string imagePath)
        {
            if (string.IsNullOrEmpty(imagePath)) throw new ArgumentNullException(nameof(imagePath));
            if (!File.Exists(imagePath)) throw new FileNotFoundException("Image not found", imagePath);

            try
            {
                var ocr = new Ocr();
                if (!ocr.IsAvailable)
                    throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

                var lines = ocr.ConvertToText(imagePath);
                if (lines == null || lines.Length == 0)
                    return string.Empty;

                var sb = new StringBuilder();
                foreach (var line in lines)
                {
                    if (!string.IsNullOrEmpty(line.Text))
                    {
                        if (sb.Length > 0) sb.AppendLine();
                        sb.Append(line.Text);
                    }
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("SnippingToolOcr invocation failed.", ex);
            }
        }

        public string ExtractTextFromImageSnippingToolOcr(Stream imageStream)
        {
            if (imageStream == null) throw new ArgumentNullException(nameof(imageStream));

            var tempPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".tmpimg");
            try
            {
                if (imageStream.CanSeek) imageStream.Position = 0;
                using (var fs = File.Create(tempPath)) imageStream.CopyTo(fs);
                return ExtractTextFromImageSnippingToolOcr(tempPath);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }

        // -------------------- WinRT OCR --------------------
        public string ExtractTextFromImageWinRT(string imagePath, string language = "ja")
        {
            if (string.IsNullOrEmpty(imagePath)) throw new ArgumentNullException(nameof(imagePath));
            if (!File.Exists(imagePath)) throw new FileNotFoundException("Image not found", imagePath);

            try
            {
                using var fs = File.OpenRead(imagePath);
                IRandomAccessStream rand = fs.AsRandomAccessStream();

                var decoder = BitmapDecoder.CreateAsync(rand).AsTask().GetAwaiter().GetResult();
                using var softwareBitmap = decoder.GetSoftwareBitmapAsync().AsTask().GetAwaiter().GetResult();

                // Convert to Gray8 which works well for OCR; if conversion fails try Bgra8.
                SoftwareBitmap bitmapForOcr;
                try
                {
                    bitmapForOcr = SoftwareBitmap.Convert(softwareBitmap, BitmapPixelFormat.Gray8, BitmapAlphaMode.Ignore);
                }
                catch
                {
                    bitmapForOcr = SoftwareBitmap.Convert(softwareBitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                }

                using (bitmapForOcr)
                {
                    var ocrEngine = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(new Language("en"));
                    var ocrResult = ocrEngine.RecognizeAsync(bitmapForOcr).AsTask().GetAwaiter().GetResult();
                    return ocrResult?.Text ?? string.Empty;
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("WinRT OCR invocation failed.", ex);
            }
        }

        // Backwards-compatible aliases (some callers/tests use WinRt naming)
        public string ExtractTextFromImageWinRt(string imagePath, string language = "ja") => ExtractTextFromImageWinRT(imagePath, language);
        public string ExtractTextFromImageWinRt(Stream imageStream, string language = "ja") => ExtractTextFromImageWinRT(imageStream, language);

        public string ExtractTextFromImageWinRT(Stream imageStream, string language = "ja")
        {
            if (imageStream == null) throw new ArgumentNullException(nameof(imageStream));

            try
            {
                if (imageStream.CanSeek) imageStream.Position = 0;

                using var mem = new InMemoryRandomAccessStream();
                using (var outStream = mem.AsStreamForWrite())
                {
                    imageStream.CopyTo(outStream);
                    outStream.Flush();
                }

                mem.Seek(0);
                var decoder = BitmapDecoder.CreateAsync(mem).AsTask().GetAwaiter().GetResult();
                using var softwareBitmap = decoder.GetSoftwareBitmapAsync().AsTask().GetAwaiter().GetResult();

                SoftwareBitmap bitmapForOcr;
                try
                {
                    bitmapForOcr = SoftwareBitmap.Convert(softwareBitmap, BitmapPixelFormat.Gray8, BitmapAlphaMode.Ignore);
                }
                catch
                {
                    bitmapForOcr = SoftwareBitmap.Convert(softwareBitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                }

                using (bitmapForOcr)
                {
                    using var grayScaleBitmapForOcr2 = ResizeAndConvertToGray(bitmapForOcr);
                    var grayScaleBitmapForOcr = bitmapForOcr;

                    OcrEngine? ocrEngine = null;
                    try
                    {
                        var lang = new Language(language);
                        ocrEngine = OcrEngine.TryCreateFromLanguage(lang);
                    }
                    catch { }

                    ocrEngine ??= OcrEngine.TryCreateFromUserProfileLanguages();
                    if (ocrEngine == null) throw new InvalidOperationException($"Failed to create OcrEngine for language '{language}' or user profile languages.");

                    var ocrResult = ocrEngine.RecognizeAsync(grayScaleBitmapForOcr).AsTask().GetAwaiter().GetResult();
                    var recognized = ocrResult?.Text ?? string.Empty;
                    return recognized.Replace(" ", "");
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("WinRT OCR invocation failed.", ex);
            }
        }

        // -------------------- Tesseract --------------------
        public string ExtractTextFromImageTesseract(string imagePath, string? tessDataPath = null, string language = "eng")
        {
            if (string.IsNullOrEmpty(imagePath)) throw new ArgumentNullException(nameof(imagePath));
            if (!File.Exists(imagePath)) throw new FileNotFoundException("Image not found", imagePath);

            tessDataPath ??= Path.Combine(AppContext.BaseDirectory, "tessdata");
            if (!Directory.Exists(tessDataPath)) throw new DirectoryNotFoundException($"tessdata folder not found: {tessDataPath}");

            try
            {
                using var engine = new TesseractEngine(tessDataPath, language, EngineMode.Default);
                using var pix = Pix.LoadFromFile(imagePath);
                using var page = engine.Process(pix);

                var text = page.GetText();
                return text ?? string.Empty;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Tesseract invocation failed.", ex);
            }
        }

        public string ExtractTextFromImageTesseract(Stream imageStream, string? tessDataPath = null, string language = "eng")
        {
            if (imageStream == null) throw new ArgumentNullException(nameof(imageStream));

            var tempPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".tmpimg");
            try
            {
                if (imageStream.CanSeek) imageStream.Position = 0;
                using (var fs = File.Create(tempPath)) imageStream.CopyTo(fs);
                return ExtractTextFromImageTesseract(tempPath, tessDataPath, language);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }

        public string CreatePreprocessedImageForOcr(string imagePath)
        {
            var tempPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            CreatePreprocessedImageForOcr(imagePath, tempPath, OcrNoiseBrightnessThreshold);
            return tempPath;
        }

        public void CreatePreprocessedImageForOcr(string imagePath, string tempPath, int ocrNoiseBrightnessThreshold)
        {
            using var fs = File.OpenRead(imagePath);
            using var input = fs.AsRandomAccessStream();
            var decoder = BitmapDecoder.CreateAsync(input).AsTask().GetAwaiter().GetResult();
            var pixelData = decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage).AsTask().GetAwaiter().GetResult();

            var pixels = pixelData.DetachPixelData();
            for (var i = 0; i <= pixels.Length - 4; i += 4)
            {
                var brightness = (pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3;
                if (brightness < ocrNoiseBrightnessThreshold)
                {
                    pixels[i] = 0;
                    pixels[i + 1] = 0;
                    pixels[i + 2] = 0;
                }
            }

            using var output = new InMemoryRandomAccessStream();
            var encoder = BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output).AsTask().GetAwaiter().GetResult();
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                decoder.PixelWidth,
                decoder.PixelHeight,
                decoder.DpiX,
                decoder.DpiY,
                pixels);
            encoder.FlushAsync().AsTask().GetAwaiter().GetResult();

            output.Seek(0);
            using var outStream = File.Create(tempPath);
            output.AsStreamForRead().CopyTo(outStream);
        }

        // 解像度を scale 倍にして Gray8 の SoftwareBitmap を返す（同期呼び出し）。
        // scale: 1 以上の整数（例: 2）
        private SoftwareBitmap ResizeAndConvertToGray(SoftwareBitmap src, int scale = 2)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (scale <= 1) return SoftwareBitmap.Convert(src, BitmapPixelFormat.Gray8, BitmapAlphaMode.Ignore);

            var toEncode = src.BitmapPixelFormat == BitmapPixelFormat.Bgra8
                ? src
                : SoftwareBitmap.Convert(src, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

            using var mem = new InMemoryRandomAccessStream();
            var encoder = BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, mem).AsTask().GetAwaiter().GetResult();
            encoder.SetSoftwareBitmap(toEncode);

            encoder.BitmapTransform.ScaledWidth = (uint)(src.PixelWidth * scale);
            encoder.BitmapTransform.ScaledHeight = (uint)(src.PixelHeight * scale);

            encoder.FlushAsync().AsTask().GetAwaiter().GetResult();

            mem.Seek(0);
            var decoder = BitmapDecoder.CreateAsync(mem).AsTask().GetAwaiter().GetResult();
            var resized = decoder.GetSoftwareBitmapAsync().AsTask().GetAwaiter().GetResult();

            var gray = SoftwareBitmap.Convert(resized, BitmapPixelFormat.Gray8, BitmapAlphaMode.Ignore);
            return gray;
        }
    }
}
