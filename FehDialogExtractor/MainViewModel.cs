using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.UI.Popups;

namespace FehDialogExtractor
{
    public class MainViewModel : INotifyPropertyChanged
    {
        public ICommand NavigateCommand { get; }
        public ICommand CaptureCommand { get; }
        public ICommand StartCaptureImagesCommand { get; }
        public ICommand OpenImageCommand { get; }
        public ICommand ExtractCommand { get; }
        public ICommand SaveCommand { get; }

        private const double CaptureCorrelationThreshold = 0.925;
        private const int CaptureComparisonWidth = 160;
        private const int CaptureComparisonHeight = 90;

        private string? _currentImagePath;
        private string _extractedText = string.Empty;
        private BitmapImage? _previewImage;
        private OcrMethod _selectedOcrMethod = OcrMethod.WinRT;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string ExtractedText
        {
            get => _extractedText;
            set
            {
                if (_extractedText != value)
                {
                    _extractedText = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExtractedText)));
                }
            }
        }

        private string _urlText = "https://www.youtube.com/@NintendoMobile/videos";
        public string UrlText
        {
            get => _urlText;
            set
            {
                if (_urlText != value)
                {
                    _urlText = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UrlText)));
                }
            }
        }

        public BitmapImage? PreviewImage
        {
            get => _previewImage;
            private set
            {
                if (_previewImage != value)
                {
                    _previewImage = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PreviewImage)));
                }
            }
        }

        public OcrMethod SelectedOcrMethod
        {
            get => _selectedOcrMethod;
            set
            {
                _ = SetProperty(ref _selectedOcrMethod, value);
            }
        }

        private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return false;

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            return true;
        }

        public Array OcrMethods => Enum.GetValues(typeof(OcrMethod));

        public bool IsCapturing
        {
            get;
            set => _ = SetProperty(ref field, value);
        }

        public MainViewModel()
        {
            NavigateCommand = new AsyncRelayCommand(async p =>
            {
                var webView = p as WebView2;
                if (webView != null)
                    await NavigateToUrlAsync(webView, UrlText);
            });

            StartCaptureImagesCommand = new AsyncRelayCommand(async p =>
            {
                var webView = p as WebView2 ?? throw new ArgumentException("WebView2 is required.", nameof(p));

                if (webView.CoreWebView2 == null)
                    await webView.EnsureCoreWebView2Async();

                if (IsCapturing)
                {
                    IsCapturing = false;
                    return;
                }

                IsCapturing = true;
                try
                {
                    await CaptureImagesPeriodicallyAsync(webView);
                }
                catch (Exception exception)
                {
                    await webView.Dispatcher.InvokeAsync(async () =>
                    {
                        MessageDialog dialog = new($"{exception.Message}\n{exception.StackTrace}");
                        await dialog.ShowAsync();
                    }).Task.Unwrap();
                }
                finally
                {
                    IsCapturing = false;
                }
            });

            CaptureCommand = new AsyncRelayCommand(async p =>
            {
                var webView = p as WebView2;
                if (webView != null)
                {
                    var settingsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../azurevision.json");
                    try
                    {
                        var extractedText = await CaptureAndExtractFromWebViewAsync(webView, settingsPath);
                        extractedText = extractedText
                            .Replace(" ", "")
                            .Replace("·", "・")
                            ;

                        if (string.IsNullOrEmpty(ExtractedText))
                        {
                            ExtractedText = extractedText;
                        }
                        else
                        {
                            ExtractedText += "\n\n====================\n\n" + extractedText;
                        }
                    }
                    catch (Exception exception)
                    {
                        ExtractedText = $"Error during capture and OCR: {exception.Message}";
                    }
                }
            });

            OpenImageCommand = new RelayCommand(p =>
            {
                var ofd = new OpenFileDialog { Filter = "Image Files|*.png;*.jpg;*.jpeg;*.bmp|All Files|*.*" };
                if (ofd.ShowDialog() == true)
                {
                    LoadImage(ofd.FileName);
                }
            });

            ExtractCommand = new AsyncRelayCommand(async p =>
            {
                if (string.IsNullOrEmpty(_currentImagePath) || !File.Exists(_currentImagePath))
                {
                    ExtractedText = "Open an image first.";
                    return;
                }

                ExtractedText = await ExtractTextFromImage();
            });

            SaveCommand = new RelayCommand(p =>
            {
                var sfd = new SaveFileDialog { Filter = "Text File|*.txt|All Files|*.*" };
                if (sfd.ShowDialog() == true)
                {
                    SaveTextToFile(sfd.FileName);
                }
            });
        }

        public void LoadImage(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                throw new FileNotFoundException("Image file not found.", path);

            _currentImagePath = path;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(_currentImagePath);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();

            PreviewImage = bmp;
        }

        public async Task NavigateToUrlAsync(WebView2? webView, string url)
        {
            if (webView == null)
                throw new ArgumentNullException(nameof(webView));

            if (string.IsNullOrWhiteSpace(url))
                return;

            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url;

            if (webView.CoreWebView2 == null)
                await webView.EnsureCoreWebView2Async();

            webView.CoreWebView2.Navigate(url);
        }

        public async Task<string> CaptureAndExtractFromWebViewAsync(WebView2? webView, string azureSettingsPath)
        {
            if (webView == null)
                throw new ArgumentNullException(nameof(webView));

            if (webView.CoreWebView2 == null)
                await webView.EnsureCoreWebView2Async();

            using var ms = new MemoryStream();
            await webView.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;

            OcrMethod method = OcrMethod.SnippingToolOcr;
            var ocr = new OcrService();
            string text = string.Empty;
            switch (method)
            {
                case OcrMethod.SnippingToolOcr:
                    {
                        text = ocr.ExtractTextFromImageSnippingToolOcr(ms);
                    }
                    break;
                case OcrMethod.AzureVision:
                    {
                        var settings = AzureVisionSettings.LoadAzureVisionSettings(azureSettingsPath);
                        text = await ocr.ExtractTextFromImageAzureVision(ms, settings.Endpoint, settings.ApiKey);
                    }
                    break;
            }



            var result = RemoveUnneccesaryLineBreaks((text), 
                ["、", "かつ", "で", "の", "が", "を", "。", "は", "や", "に", "と", "か"]);
            result = result.Replace(Environment.NewLine+"(", "(");
            return result
                .Replace("·", "・");
        }

        private async Task CaptureImagesPeriodicallyAsync(WebView2 webView)
        {
            var captureStartedAt = DateTime.Now;
            var captureDirectory = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                $"Capture-{captureStartedAt:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(captureDirectory);

            CapturedFrame? previousFrame = null;
            var previousFrameHadHighCorrelation = false;

            while (IsCapturing)
            {
                var currentFrame = await CaptureFrameAsync(webView, captureStartedAt);

                if (previousFrame == null)
                {
                    previousFrame = currentFrame;
                }
                else
                {
                    var correlation = CalculateCorrelation(previousFrame.ComparisonPixels, currentFrame.ComparisonPixels);
                    if (correlation >= CaptureCorrelationThreshold)
                    {
                        previousFrameHadHighCorrelation = true;
                    }
                    else
                    {
                        if (previousFrameHadHighCorrelation)
                        {
                            SaveCapturedFrame(captureDirectory, previousFrame);
                        }

                        previousFrame = currentFrame;
                        previousFrameHadHighCorrelation = false;
                    }
                }

                if (!IsCapturing)
                    break;

                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            if (previousFrame != null && previousFrameHadHighCorrelation)
            {
                SaveCapturedFrame(captureDirectory, previousFrame);
            }
        }

        private async Task<CapturedFrame> CaptureFrameAsync(WebView2 webView, DateTime captureStartedAt)
        {
            using var stream = new MemoryStream();
            await webView.CoreWebView2.CapturePreviewAsync(
                Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,
                stream);

            var imageBytes = stream.ToArray();
            var comparisonPixels = CreateComparisonPixels(imageBytes);
            var elapsed = DateTime.Now - captureStartedAt;
            return new CapturedFrame(imageBytes, comparisonPixels, elapsed);
        }

        private static byte[] CreateComparisonPixels(byte[] imageBytes)
        {
            using var stream = new MemoryStream(imageBytes);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);

            BitmapSource source = decoder.Frames[0];
            if (source.PixelWidth != CaptureComparisonWidth || source.PixelHeight != CaptureComparisonHeight)
            {
                source = new TransformedBitmap(
                    source,
                    new ScaleTransform(
                        (double)CaptureComparisonWidth / source.PixelWidth,
                        (double)CaptureComparisonHeight / source.PixelHeight));
            }

            var grayBitmap = new FormatConvertedBitmap(source, PixelFormats.Gray8, null, 0);
            var pixels = new byte[grayBitmap.PixelWidth * grayBitmap.PixelHeight];
            grayBitmap.CopyPixels(pixels, grayBitmap.PixelWidth, 0);
            return pixels;
        }

        private static double CalculateCorrelation(byte[] previousPixels, byte[] currentPixels)
        {
            if (previousPixels.Length != currentPixels.Length)
                return 0;

            var count = previousPixels.Length;
            double sumPrevious = 0;
            double sumCurrent = 0;
            double sumPreviousSquared = 0;
            double sumCurrentSquared = 0;
            double sumProduct = 0;

            for (var i = 0; i < count; i++)
            {
                var previous = previousPixels[i];
                var current = currentPixels[i];

                sumPrevious += previous;
                sumCurrent += current;
                sumPreviousSquared += previous * previous;
                sumCurrentSquared += current * current;
                sumProduct += previous * current;
            }

            var numerator = (count * sumProduct) - (sumPrevious * sumCurrent);
            var previousDenominator = (count * sumPreviousSquared) - (sumPrevious * sumPrevious);
            var currentDenominator = (count * sumCurrentSquared) - (sumCurrent * sumCurrent);
            var denominator = Math.Sqrt(previousDenominator * currentDenominator);

            if (denominator <= double.Epsilon)
            {
                return previousPixels.AsSpan().SequenceEqual(currentPixels) ? 1 : 0;
            }

            return numerator / denominator;
        }

        private static void SaveCapturedFrame(string captureDirectory, CapturedFrame frame)
        {
            var filePath = Path.Combine(captureDirectory, $"capture-{FormatElapsedTime(frame.Elapsed)}.png");
            File.WriteAllBytes(filePath, frame.ImageBytes);
        }

        private static string FormatElapsedTime(TimeSpan elapsed)
        {
            return $"{(int)elapsed.TotalHours:00}{elapsed.Minutes:00}{elapsed.Seconds:00}";
        }

        private sealed record CapturedFrame(byte[] ImageBytes, byte[] ComparisonPixels, TimeSpan Elapsed);

        private async Task<string> ExtractTextFromImage()
        {
            try
            {
                var ocr = new OcrService();

                var settings = new OcrSettings();
                if (SelectedOcrMethod == OcrMethod.AzureVision)
                {
                    var azure = AzureVisionSettings.LoadAzureVisionSettings(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../azurevision.json"));
                    settings.AzureVisionEndPoint = azure.Endpoint;
                    settings.AzureVisionApiKey = azure.ApiKey;
                }

                // Run OCR on background thread to avoid blocking UI
                var text = await Task.Run(() => ocr.ExtractTextFromImage(_currentImagePath, SelectedOcrMethod, settings));
                return text ?? string.Empty;
            }
            catch (FileNotFoundException)
            {
                return "tessdata not found or image missing.";
            }
            catch (Exception ex)
            {
                return "OCR failed: " + ex.Message;
            }
        }

        private string RemoveUnneccesaryLineBreaks(string str, IEnumerable<string> lineEndStrings)
        {
            string result = str;
            foreach (var endStr in lineEndStrings)
            {
                result = result.Replace(endStr + Environment.NewLine, endStr);
            }
            return result;
        }

        public async Task<string?> ExtractTextFromCurrentImageAsync()
        {
            if (string.IsNullOrEmpty(_currentImagePath) || !File.Exists(_currentImagePath))
                throw new FileNotFoundException("Open an image first.");

            // Use reflection as before to avoid direct dependency at compile time
            var asm = Assembly.Load(new AssemblyName("Tesseract"));
            if (asm == null)
                throw new InvalidOperationException("Tesseract assembly not found.");

            var tessDataPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tessdata");

            var engineType = asm.GetType("Tesseract.TesseractEngine");
            var pixType = asm.GetType("Tesseract.Pix");
            var engineModeType = asm.GetType("Tesseract.EngineMode");

            if (engineType == null || pixType == null)
                throw new InvalidOperationException("Tesseract types not found in assembly.");

            object? engine = null;
            if (engineModeType != null)
            {
                var defaultField = engineModeType.GetField("Default");
                object? engineModeValue = defaultField?.GetValue(null);
                engine = Activator.CreateInstance(engineType, new object?[] { tessDataPath, "eng", engineModeValue });
            }
            else
            {
                engine = Activator.CreateInstance(engineType, new object?[] { tessDataPath, "eng" });
            }

            if (engine == null)
                throw new InvalidOperationException("Failed to create Tesseract engine instance.");

            var loadMethod = pixType.GetMethod("LoadFromFile", BindingFlags.Public | BindingFlags.Static);
            if (loadMethod == null)
                throw new InvalidOperationException("Pix.LoadFromFile not found.");

            var pix = loadMethod.Invoke(null, new object?[] { _currentImagePath });
            if (pix == null)
                throw new InvalidOperationException("Failed to load image into Pix.");

            var processMethod = engineType.GetMethod("Process", new Type[] { pixType });
            if (processMethod == null)
                throw new InvalidOperationException("Engine.Process(Pix) not found.");

            using var page = processMethod.Invoke(engine, new object?[] { pix }) as IDisposable;
            if (page == null)
                throw new InvalidOperationException("Failed to process image.");

            var pageType = page.GetType();
            var getTextMethod = pageType.GetMethod("GetText", BindingFlags.Public | BindingFlags.Instance);
            if (getTextMethod == null)
                throw new InvalidOperationException("Page.GetText not found.");

            var text = getTextMethod.Invoke(page, Array.Empty<object>()) as string;
            ExtractedText = text ?? string.Empty;

            if (engine is IDisposable disposableEngine)
                disposableEngine.Dispose();

            return text;
        }

        public void SaveTextToFile(string path)
        {
            File.WriteAllText(path, ExtractedText ?? string.Empty);
        }
    }
}
