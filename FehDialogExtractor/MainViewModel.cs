using FehDialogExtractor.Sevices;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using Microsoft.WindowsAPICodePack.Dialogs;
using SnippingToolOcr;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FehDialogExtractor.Utilities;

namespace FehDialogExtractor
{
    public record StringConversionInfo(string Source, string Destination);

    public class MainViewModel : INotifyPropertyChanged
    {
        public ICommand NavigateCommand { get; }
        public ICommand CaptureCommand { get; }
        public ICommand StartCaptureImagesCommand { get; }
        public ICommand ForceCaptureImageCommand { get; }
        public ICommand OpenImageCommand { get; }
        public ICommand ExtractCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand RegisterSkillCommand { get; }
        public ICommand ExtractTextFromFolderImagesCommand { get; }
        public ICommand BrowseHtmlToDatabasePathCommand { get; }
        public ICommand RunHtmlToDatabaseCommand { get; }
        public ICommand BrowseCaptureOutputDirectoryCommand { get; }
        public ICommand OpenCaptureOutputDirectoryCommand { get; }
        public ICommand BrowseFaceRecognitionOutputDirectoryCommand { get; }
        public ICommand RunFaceRecognitionCommand { get; }

        private const double DefaultCaptureCorrelationThreshold = 0.925;
        private const int DefaultCaptureTargetSampleCount = 4096;
        private const int CaptureComparisonWidth = 160;
        private const int CaptureComparisonHeight = 90;

        private string? _currentImagePath;
        private string _extractedText = string.Empty;
        private BitmapImage? _previewImage;
        private OcrMethod _selectedOcrMethod = OcrMethod.SnippingToolOcr;
        private readonly ObservableCollection<LogItem> _logs = new();
        private readonly FaceRecognitionService _faceRecognitionService = new();
        private string _htmlToDatabaseTopicUrl = "https://shadows.nintendo.com/ja-JP/topics/231/";
        private string _htmlToDatabasePath = @"F:\trunk\Websites\fire-emblem.fun\db\fe-shadows.sqlite3";
        private string _captureOutputDirectory = string.Empty;
        private string _faceRecognitionOutputDirectory = string.Empty;
        private int _captureIntervalMilliseconds = 500;
        private bool _isCaptureCorrelationEnabled = true;
        private bool _isCaptureFullPixelSampling;
        private double _captureCorrelationThreshold = DefaultCaptureCorrelationThreshold;
        private int _captureTargetSampleCount = DefaultCaptureTargetSampleCount;
        private double? _mainWindowLeft;
        private double? _mainWindowTop;
        private double? _mainWindowWidth;
        private double? _mainWindowHeight;
        private bool? _isMainWindowMaximized;
        private int _selectedOcrSettingTabIndex;
        private string? _activeCaptureDirectory;
        private readonly SemaphoreSlim _captureFrameLock = new(1, 1);
        private bool _isLoadingUserSettings;
        private readonly string _userSettingsFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FehDialogExtractor",
            "user-settings.json");

        public ReadOnlyObservableCollection<LogItem> Logs { get; }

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

        public string HtmlToDatabaseTopicUrl
        {
            get => _htmlToDatabaseTopicUrl;
            set
            {
                if (SetProperty(ref _htmlToDatabaseTopicUrl, value))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public string HtmlToDatabasePath
        {
            get => _htmlToDatabasePath;
            set
            {
                if (SetProperty(ref _htmlToDatabasePath, value))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public string CaptureOutputDirectory
        {
            get => _captureOutputDirectory;
            set => _ = SetProperty(ref _captureOutputDirectory, value);
        }

        public string FaceRecognitionOutputDirectory
        {
            get => _faceRecognitionOutputDirectory;
            set => _ = SetProperty(ref _faceRecognitionOutputDirectory, value);
        }

        public int CaptureIntervalMilliseconds
        {
            get => _captureIntervalMilliseconds;
            set => _ = SetProperty(ref _captureIntervalMilliseconds, Math.Max(1, value));
        }

        public bool IsCaptureCorrelationEnabled
        {
            get => _isCaptureCorrelationEnabled;
            set => _ = SetProperty(ref _isCaptureCorrelationEnabled, value);
        }

        public double CaptureCorrelationThreshold
        {
            get => _captureCorrelationThreshold;
            set => _ = SetProperty(ref _captureCorrelationThreshold, Math.Clamp(value, 0.0, 1.0));
        }

        public bool IsCaptureFullPixelSampling
        {
            get => _isCaptureFullPixelSampling;
            set => _ = SetProperty(ref _isCaptureFullPixelSampling, value);
        }

        public int CaptureTargetSampleCount
        {
            get => _captureTargetSampleCount;
            set => _ = SetProperty(ref _captureTargetSampleCount, Math.Max(1, value));
        }

        public double? MainWindowLeft
        {
            get => _mainWindowLeft;
            set => _ = SetProperty(ref _mainWindowLeft, value);
        }

        public double? MainWindowTop
        {
            get => _mainWindowTop;
            set => _ = SetProperty(ref _mainWindowTop, value);
        }

        public double? MainWindowWidth
        {
            get => _mainWindowWidth;
            set => _ = SetProperty(ref _mainWindowWidth, value);
        }

        public double? MainWindowHeight
        {
            get => _mainWindowHeight;
            set => _ = SetProperty(ref _mainWindowHeight, value);
        }

        public bool? IsMainWindowMaximized
        {
            get => _isMainWindowMaximized;
            set => _ = SetProperty(ref _isMainWindowMaximized, value);
        }

        public int SelectedOcrSettingTabIndex
        {
            get => _selectedOcrSettingTabIndex;
            set => _ = SetProperty(ref _selectedOcrSettingTabIndex, Math.Max(0, value));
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

        public bool IsHtmlToDatabaseRunning
        {
            get;
            set
            {
                if (SetProperty(ref field, value))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public MainViewModel()
        {
            Logs = new ReadOnlyObservableCollection<LogItem>(_logs);
            LoadUserSettings();

            NavigateCommand = new AsyncRelayCommand(async p =>
            {
                var webView = p as WebView2;
                if (webView != null)
                    await NavigateToUrlAsync(webView, UrlText);
            });

            RegisterSkillCommand = new AsyncRelayCommand(async p =>
            {
                var imageFolderPath = SelectFolder("スキル画像が保存されているフォルダを選択してください");
                if (string.IsNullOrEmpty(imageFolderPath))
                    return;

                _ = Task.Run(() =>
                {
                    try
                    {
                        var ocr = new Ocr();
                        if (!ocr.IsAvailable)
                            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

                        var imageFilePaths = Directory.EnumerateFiles(imageFolderPath, "*.png");

                        string dbPath = @"F:\trunk\Websites\fire-emblem.fun\db\feh-skills.sqlite3";
                        ExtractedText = "";
                        foreach (var imageFilePath in imageFilePaths)
                        {
                            WriteLog($"処理中..{imageFilePath}");
                            if (!SkillInfoExtractor.ExaminesIsSkillInfoImage(imageFilePath))
                            {
                                WriteLog("スキップ");
                                continue;
                            }
                            var skillInfos = SkillInfoExtractor.ExtractSKillInfos(imageFilePath);
                            foreach (var skillInfo in skillInfos)
                            {
                                ExtractedText += skillInfo.name + Environment.NewLine;
                                WriteLog($"detected {skillInfo.name}");
                            }
                            SkillInfoExtractor.AddSkillRowsToSqlite3Db(skillInfos, dbPath);
                            WriteLog("登録完了");
                        }

                        WriteLog("全ての画像のスキル登録処理が完了しました");
                    }
                    catch (Exception exception)
                    {
                        WriteError($"スキル登録処理でエラーが発生しました: {exception.Message}");
                    }
                });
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
                        WriteError($"{exception.Message}\n{exception.StackTrace}");
                    }).Task.Unwrap();
                }
                finally
                {
                    _activeCaptureDirectory = null;
                    IsCapturing = false;
                }
            });

            ForceCaptureImageCommand = new AsyncRelayCommand(async p =>
            {
                var webView = p as WebView2 ?? throw new ArgumentException("WebView2 is required.", nameof(p));
                if (webView.CoreWebView2 == null)
                    await webView.EnsureCoreWebView2Async();

                var captureDirectory = !string.IsNullOrWhiteSpace(_activeCaptureDirectory)
                    ? _activeCaptureDirectory
                    : ResolveCaptureDirectory();

                var currentFrame = await CaptureFrameAsync(webView);
                SaveCapturedFrame(captureDirectory, currentFrame);
                WriteLog($"強制キャプチャ保存: {Path.GetFileName(captureDirectory)}");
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

            ExtractTextFromFolderImagesCommand = new AsyncRelayCommand(async p =>
            {
                var imageFolderPath = SelectFolder("テキスト抽出したい画像が保存されているフォルダを選択してください");
                if (string.IsNullOrEmpty(imageFolderPath))
                    return;

                _ = Task.Run(() =>
                {
                    try
                    {
                        var ocr = new Ocr();
                        if (!ocr.IsAvailable)
                            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

                        var imageFilePaths = Directory.EnumerateFiles(imageFolderPath, "*.png");
                        foreach (var imageFilePath in imageFilePaths)
                        {
                            WriteLog($"処理中..{imageFilePath}");
                            var lines = ocr.ConvertToText(imageFilePath);
                            StringBuilder sb = new StringBuilder();
                            foreach (var line in lines)
                            {
                                sb.AppendLine(line.Text);
                            }
                            ExtractedText += sb.ToString() + Environment.NewLine + "====================" + Environment.NewLine;
                        }

                        WriteLog("全ての画像のテキスト抽出処理が完了しました");
                    }
                    catch (Exception exception)
                    {
                        WriteError($"テキスト抽出処理でエラーが発生しました: {exception.Message}");
                    }
                });
            });

            SaveCommand = new RelayCommand(p =>
            {
                var sfd = new SaveFileDialog { Filter = "Text File|*.txt|All Files|*.*" };
                if (sfd.ShowDialog() == true)
                {
                    SaveTextToFile(sfd.FileName);
                }
            });

            BrowseHtmlToDatabasePathCommand = new RelayCommand(p =>
            {
                var ofd = new OpenFileDialog
                {
                    Filter = "SQLite Database|*.sqlite3;*.db;*.sqlite|All Files|*.*",
                    FileName = HtmlToDatabasePath,
                };

                if (ofd.ShowDialog() == true)
                {
                    HtmlToDatabasePath = ofd.FileName;
                }
            });

            BrowseCaptureOutputDirectoryCommand = new RelayCommand(p =>
            {
                var selectedPath = SelectFolder("キャプチャ画像の保存先フォルダを選択してください");
                if (!string.IsNullOrEmpty(selectedPath))
                {
                    CaptureOutputDirectory = selectedPath;
                }
            });

            OpenCaptureOutputDirectoryCommand = new RelayCommand(p =>
            {
                try
                {
                    var directoryPath = string.IsNullOrWhiteSpace(CaptureOutputDirectory)
                        ? AppDomain.CurrentDomain.BaseDirectory
                        : CaptureOutputDirectory.Trim();

                    Directory.CreateDirectory(directoryPath);

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{directoryPath}\"",
                        UseShellExecute = true,
                    });
                }
                catch (Exception exception)
                {
                    WriteError($"出力先フォルダを開けませんでした: {exception.Message}");
                }
            });

            BrowseFaceRecognitionOutputDirectoryCommand = new RelayCommand(p =>
            {
                var selectedPath = SelectFolder("切り出した顔画像の保存先フォルダを選択してください");
                if (!string.IsNullOrEmpty(selectedPath))
                {
                    FaceRecognitionOutputDirectory = selectedPath;
                }
            });

            RunFaceRecognitionCommand = new AsyncRelayCommand(async p =>
            {
                var outputFolderPath = FaceRecognitionOutputDirectory?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(outputFolderPath))
                {
                    WriteError("顔画像の保存先フォルダを入力してください。");
                    return;
                }

                var sourceFolderPath = SelectFolder("顔認識したい画像が保存されているフォルダを選択してください");
                if (string.IsNullOrEmpty(sourceFolderPath))
                    return;

                WriteLog($"顔認識開始: {sourceFolderPath}");
                await Task.Run(() => _faceRecognitionService.ExtractFacesFromFolder(sourceFolderPath, outputFolderPath, WriteLog, WriteError));
                WriteLog("顔認識完了");
            });

            RunHtmlToDatabaseCommand = new AsyncRelayCommand(async p =>
            {
                var topicUrl = HtmlToDatabaseTopicUrl?.Trim() ?? string.Empty;
                var databasePath = HtmlToDatabasePath?.Trim() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(topicUrl))
                {
                    WriteError("topic URL を入力してください。");
                    return;
                }

                if (string.IsNullOrWhiteSpace(databasePath))
                {
                    WriteError("DB パスを入力してください。");
                    return;
                }

                if (!File.Exists(databasePath))
                {
                    WriteError($"DB が見つかりません: {databasePath}");
                    return;
                }

                IsHtmlToDatabaseRunning = true;
                try
                {
                    WriteLog($"HtmlToDatabase 開始: {topicUrl}");
                    await Task.Run(() => FeShadowsHtmlToDatabaseImporter.HtmlToDatabase(databasePath, [topicUrl]));
                    ExtractedText = $"HtmlToDatabase 完了\nURL: {topicUrl}\nDB: {databasePath}";
                    WriteLog("HtmlToDatabase 完了");
                }
                catch (Exception exception)
                {
                    WriteError($"HtmlToDatabase 失敗: {exception.Message}");
                    ExtractedText = $"HtmlToDatabase 失敗\n{exception.Message}";
                }
                finally
                {
                    IsHtmlToDatabaseRunning = false;
                }
            }, p => !IsHtmlToDatabaseRunning);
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
                ExtractedMessage.ContinuousLineEndStrings.Keys);
            result = result.Replace(Environment.NewLine + "(", "(");
            return result
                .Replace("·", "・");
        }






        private async Task CaptureImagesPeriodicallyAsync(WebView2 webView)
        {
            var captureDirectory = ResolveCaptureDirectory();
            _activeCaptureDirectory = captureDirectory;
            var captureInterval = TimeSpan.FromMilliseconds(Math.Max(1, CaptureIntervalMilliseconds));

            CapturedFrame? previousFrame = null;
            var previousFrameHadHighCorrelation = false;

            while (IsCapturing)
            {
                var currentFrame = await CaptureFrameAsync(webView);

                if (!IsCaptureCorrelationEnabled)
                {
                    SaveCapturedFrame(captureDirectory, currentFrame);
                }
                else if (previousFrame == null)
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

                await Task.Delay(captureInterval);
            }

            if (IsCaptureCorrelationEnabled && previousFrame != null && previousFrameHadHighCorrelation)
            {
                SaveCapturedFrame(captureDirectory, previousFrame);
            }
        }

        private async Task<CapturedFrame> CaptureFrameAsync(WebView2 webView)
        {
            await _captureFrameLock.WaitAsync();
            try
            {
                using var stream = new MemoryStream();
                await webView.CoreWebView2.CapturePreviewAsync(
                    Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,
                    stream);

                var imageBytes = stream.ToArray();
                var comparisonPixels = CreateComparisonPixels(imageBytes);
                var capturedAt = DateTime.Now;
                return new CapturedFrame(imageBytes, comparisonPixels, capturedAt);
            }
            finally
            {
                _captureFrameLock.Release();
            }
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

        private double CalculateCorrelation(byte[] previousPixels, byte[] currentPixels)
        {
            if (previousPixels.Length != currentPixels.Length)
                return 0;

            var count = previousPixels.Length;
            if (count == 0)
                return 0;

            var sampleStep = IsCaptureFullPixelSampling
                ? 1
                : Math.Max(1, count / Math.Max(1, CaptureTargetSampleCount));

            var sampledCount = 0;
            double sumPrevious = 0;
            double sumCurrent = 0;
            double sumPreviousSquared = 0;
            double sumCurrentSquared = 0;
            double sumProduct = 0;

            for (var i = 0; i < count; i += sampleStep)
            {
                var previous = previousPixels[i];
                var current = currentPixels[i];

                sumPrevious += previous;
                sumCurrent += current;
                sumPreviousSquared += previous * previous;
                sumCurrentSquared += current * current;
                sumProduct += previous * current;
                sampledCount++;
            }

            if (sampledCount == 0)
                return 0;

            var numerator = (sampledCount * sumProduct) - (sumPrevious * sumCurrent);
            var previousDenominator = (sampledCount * sumPreviousSquared) - (sumPrevious * sumPrevious);
            var currentDenominator = (sampledCount * sumCurrentSquared) - (sumCurrent * sumCurrent);
            var denominator = Math.Sqrt(previousDenominator * currentDenominator);

            if (denominator <= double.Epsilon)
            {
                return previousPixels.AsSpan().SequenceEqual(currentPixels) ? 1 : 0;
            }

            return numerator / denominator;
        }

        private string ResolveCaptureDirectory()
        {
            var hasCustomOutputDirectory = !string.IsNullOrWhiteSpace(CaptureOutputDirectory);
            var baseCaptureDirectory = hasCustomOutputDirectory
                ? CaptureOutputDirectory.Trim()
                : AppDomain.CurrentDomain.BaseDirectory;
            var captureDirectory = hasCustomOutputDirectory
                ? baseCaptureDirectory
                : Path.Combine(baseCaptureDirectory, $"Capture-{DateTime.Now:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(captureDirectory);
            return captureDirectory;
        }

        private static void SaveCapturedFrame(string captureDirectory, CapturedFrame frame)
        {
            var fileNameBase = $"capture-{FormatCapturedAt(frame.CapturedAt)}";
            var filePath = Path.Combine(captureDirectory, fileNameBase + ".png");
            var suffix = 1;
            while (File.Exists(filePath))
            {
                filePath = Path.Combine(captureDirectory, $"{fileNameBase}-{suffix:00}.png");
                suffix++;
            }

            File.WriteAllBytes(filePath, frame.ImageBytes);
        }

        private static string FormatCapturedAt(DateTime capturedAt)
        {
            return capturedAt.ToString("yyyyMMdd-HHmm-ss-fff");
        }

        private sealed record CapturedFrame(byte[] ImageBytes, byte[] ComparisonPixels, DateTime CapturedAt);

        private sealed class UserSettings
        {
            public string UrlText { get; set; } = "https://www.youtube.com/@NintendoMobile/videos";
            public string CaptureOutputDirectory { get; set; } = string.Empty;
            public string FaceRecognitionOutputDirectory { get; set; } = string.Empty;
            public int CaptureIntervalMilliseconds { get; set; } = 500;
            public bool? IsCaptureCorrelationEnabled { get; set; }
            public bool? IsCaptureFullPixelSampling { get; set; }
            public double? CaptureCorrelationThreshold { get; set; }
            public int? CaptureTargetSampleCount { get; set; }
            public double? MainWindowLeft { get; set; }
            public double? MainWindowTop { get; set; }
            public double? MainWindowWidth { get; set; }
            public double? MainWindowHeight { get; set; }
            public bool? IsMainWindowMaximized { get; set; }
            public int? SelectedOcrSettingTabIndex { get; set; }
        }

        private void LoadUserSettings()
        {
            try
            {
                if (!File.Exists(_userSettingsFilePath))
                    return;

                var json = File.ReadAllText(_userSettingsFilePath);
                var settings = JsonSerializer.Deserialize<UserSettings>(json);
                if (settings == null)
                    return;

                _isLoadingUserSettings = true;
                UrlText = string.IsNullOrWhiteSpace(settings.UrlText)
                    ? "https://www.youtube.com/@NintendoMobile/videos"
                    : settings.UrlText;
                CaptureOutputDirectory = settings.CaptureOutputDirectory ?? string.Empty;
                FaceRecognitionOutputDirectory = settings.FaceRecognitionOutputDirectory ?? string.Empty;
                CaptureIntervalMilliseconds = settings.CaptureIntervalMilliseconds > 0
                    ? settings.CaptureIntervalMilliseconds
                    : 500;
                IsCaptureCorrelationEnabled = settings.IsCaptureCorrelationEnabled ?? true;
                IsCaptureFullPixelSampling = settings.IsCaptureFullPixelSampling ?? false;
                CaptureCorrelationThreshold = settings.CaptureCorrelationThreshold.HasValue
                    ? Math.Clamp(settings.CaptureCorrelationThreshold.Value, 0.0, 1.0)
                    : DefaultCaptureCorrelationThreshold;
                CaptureTargetSampleCount = settings.CaptureTargetSampleCount.HasValue
                    ? Math.Max(1, settings.CaptureTargetSampleCount.Value)
                    : DefaultCaptureTargetSampleCount;
                MainWindowLeft = settings.MainWindowLeft;
                MainWindowTop = settings.MainWindowTop;
                MainWindowWidth = settings.MainWindowWidth;
                MainWindowHeight = settings.MainWindowHeight;
                IsMainWindowMaximized = settings.IsMainWindowMaximized;
                SelectedOcrSettingTabIndex = settings.SelectedOcrSettingTabIndex.HasValue
                    ? Math.Max(0, settings.SelectedOcrSettingTabIndex.Value)
                    : 0;
            }
            catch (Exception exception)
            {
                WriteError($"ユーザー設定の読込に失敗しました: {exception.Message}");
            }
            finally
            {
                _isLoadingUserSettings = false;
            }
        }

        public void SaveUserSettings()
        {
            if (_isLoadingUserSettings)
                return;

            try
            {
                var directoryPath = Path.GetDirectoryName(_userSettingsFilePath);
                if (!string.IsNullOrEmpty(directoryPath))
                {
                    Directory.CreateDirectory(directoryPath);
                }

                var settings = new UserSettings
                {
                    UrlText = UrlText,
                    CaptureOutputDirectory = CaptureOutputDirectory ?? string.Empty,
                    FaceRecognitionOutputDirectory = FaceRecognitionOutputDirectory ?? string.Empty,
                    CaptureIntervalMilliseconds = CaptureIntervalMilliseconds,
                    IsCaptureCorrelationEnabled = IsCaptureCorrelationEnabled,
                    IsCaptureFullPixelSampling = IsCaptureFullPixelSampling,
                    CaptureCorrelationThreshold = CaptureCorrelationThreshold,
                    CaptureTargetSampleCount = CaptureTargetSampleCount,
                    MainWindowLeft = MainWindowLeft,
                    MainWindowTop = MainWindowTop,
                    MainWindowWidth = MainWindowWidth,
                    MainWindowHeight = MainWindowHeight,
                    IsMainWindowMaximized = IsMainWindowMaximized,
                    SelectedOcrSettingTabIndex = SelectedOcrSettingTabIndex,
                };
                var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_userSettingsFilePath, json);
            }
            catch (Exception exception)
            {
                WriteError($"ユーザー設定の保存に失敗しました: {exception.Message}");
            }
        }

        public async Task<string> ExtractTextFromImage()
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

        public void WriteLog(string message)
        {
            AppendLog(message, false);
        }

        public void WriteError(string message)
        {
            AppendLog(message, true);
        }

        private void AppendLog(string message, bool isError)
        {
            var text = message ?? string.Empty;
            void addAction() => _logs.Add(new LogItem(text, isError));

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                addAction();
                return;
            }

            dispatcher.Invoke(addAction);
        }

        private string? SelectFolder(string description)
        {
            using (var dialog = new CommonOpenFileDialog())
            {
                // フォルダ選択モードを有効化
                dialog.IsFolderPicker = true;
                dialog.Title = "フォルダを選択してください";

                // ダイアログを表示し、結果がOKならパスを取得
                if (dialog.ShowDialog() == CommonFileDialogResult.Ok)
                {
                    string selectedPath = dialog.FileName;
                    return selectedPath;
                }
                return null;
            }
        }

        public sealed record LogItem(string Message, bool IsError);
    }
}

