using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FehOcr.Common;

public sealed class WebCaptureService
{
    private const int ComparisonWidth = 160;
    private const int ComparisonHeight = 90;
    private readonly SemaphoreSlim _captureLock = new(1, 1);

    public async Task<byte[]> CaptureAsync(WebView2 webView)
    {
        await _captureLock.WaitAsync();
        try
        {
            if (webView.CoreWebView2 == null)
                await webView.EnsureCoreWebView2Async();
            using var stream = new MemoryStream();
            await webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            return stream.ToArray();
        }
        finally
        {
            _captureLock.Release();
        }
    }

    public async Task RunAsync(WebView2 webView, string directory, int intervalMilliseconds,
        Func<bool> isRunning, Func<bool> correlationEnabled, Func<double> threshold,
        Func<bool> fullSampling, Func<int> sampleCount)
    {
        Directory.CreateDirectory(directory);
        CapturedFrame? previous = null;
        var previousStable = false;
        while (isRunning())
        {
            var current = await CaptureFrameAsync(webView);
            if (!correlationEnabled())
                SaveFrame(directory, current);
            else if (previous == null)
                previous = current;
            else if (CalculateCorrelation(previous.Pixels, current.Pixels, fullSampling(), sampleCount()) >= threshold())
                previousStable = true;
            else
            {
                if (previousStable)
                    SaveFrame(directory, previous);
                previous = current;
                previousStable = false;
            }
            if (isRunning())
                await Task.Delay(Math.Max(1, intervalMilliseconds));
        }
        if (correlationEnabled() && previous != null && previousStable)
            SaveFrame(directory, previous);
    }

    public async Task SaveCurrentAsync(WebView2 webView, string directory)
    {
        Directory.CreateDirectory(directory);
        SaveFrame(directory, await CaptureFrameAsync(webView));
    }

    public static string ResolveDirectory(string? outputDirectory)
    {
        var hasCustomDirectory = !string.IsNullOrWhiteSpace(outputDirectory);
        var baseDirectory = hasCustomDirectory ? outputDirectory!.Trim() : AppDomain.CurrentDomain.BaseDirectory;
        var directory = hasCustomDirectory ? baseDirectory : Path.Combine(baseDirectory, $"Capture-{DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private async Task<CapturedFrame> CaptureFrameAsync(WebView2 webView)
    {
        var bytes = await CaptureAsync(webView);
        using var stream = new MemoryStream(bytes);
        BitmapSource source = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        if (source.PixelWidth != ComparisonWidth || source.PixelHeight != ComparisonHeight)
            source = new TransformedBitmap(source, new ScaleTransform((double)ComparisonWidth / source.PixelWidth, (double)ComparisonHeight / source.PixelHeight));
        var gray = new FormatConvertedBitmap(source, PixelFormats.Gray8, null, 0);
        var pixels = new byte[gray.PixelWidth * gray.PixelHeight];
        gray.CopyPixels(pixels, gray.PixelWidth, 0);
        return new CapturedFrame(bytes, pixels, DateTime.Now);
    }

    internal static double CalculateCorrelation(byte[] previous, byte[] current, bool fullSampling, int sampleCount)
    {
        if (previous.Length != current.Length || previous.Length == 0)
            return 0;
        var step = fullSampling ? 1 : Math.Max(1, previous.Length / Math.Max(1, sampleCount));
        var count = 0;
        double sumPrevious = 0, sumCurrent = 0, squaredPrevious = 0, squaredCurrent = 0, product = 0;
        for (var i = 0; i < previous.Length; i += step)
        {
            sumPrevious += previous[i];
            sumCurrent += current[i];
            squaredPrevious += previous[i] * previous[i];
            squaredCurrent += current[i] * current[i];
            product += previous[i] * current[i];
            count++;
        }
        var numerator = count * product - sumPrevious * sumCurrent;
        var denominator = Math.Sqrt((count * squaredPrevious - sumPrevious * sumPrevious) * (count * squaredCurrent - sumCurrent * sumCurrent));
        return denominator <= double.Epsilon ? (previous.AsSpan().SequenceEqual(current) ? 1 : 0) : numerator / denominator;
    }

    private static void SaveFrame(string directory, CapturedFrame frame)
    {
        var name = $"capture-{frame.CapturedAt:yyyyMMdd-HHmm-ss-fff}";
        var path = Path.Combine(directory, name + ".png");
        var suffix = 1;
        while (File.Exists(path))
            path = Path.Combine(directory, $"{name}-{suffix++:00}.png");
        File.WriteAllBytes(path, frame.Bytes);
    }

    private sealed record CapturedFrame(byte[] Bytes, byte[] Pixels, DateTime CapturedAt);
}
