using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FehDialogExtractor.Sevices;
using FehOcr.Common;
using Microsoft.Win32;

namespace FehVideoOcr;

public partial class MainWindow : Window
{
    private const string DefaultUrl = "https://www.youtube.com/@NintendoMobile/videos";
    private readonly WebCaptureService _captureService = new();
    private readonly VideoCaptureService _videoCaptureService = new();
    private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FehVideoOcr", "user-settings.json");
    private bool _isCapturing;
    private bool _captureActive;
    private bool _isBusy;
    private bool _settingsLoadFailed;
    private string? _captureDirectory;
    private string? _navigatedUrl;

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e) => await NavigateAsync();

    private async void Navigate_Click(object sender, RoutedEventArgs e) => await NavigateAsync();

    private async void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await NavigateAsync();
        }
    }

    /// <returns>ページを開けた場合は true。</returns>
    private async Task<bool> NavigateAsync()
    {
        try
        {
            var text = UrlBox.Text.Trim();
            if (string.IsNullOrEmpty(text))
                throw new ArgumentException("URLを入力してください。");
            var url = text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? text
                : "https://" + text;
            await WebView.EnsureCoreWebView2Async();
            var completion = new TaskCompletionSource();
            void OnCompleted(object? sender, EventArgs e) => completion.TrySetResult();
            WebView.NavigationCompleted += OnCompleted;
            try
            {
                WebView.CoreWebView2.Navigate(url);
                _navigatedUrl = text;
                await completion.Task.WaitAsync(TimeSpan.FromSeconds(60));
            }
            finally
            {
                WebView.NavigationCompleted -= OnCompleted;
            }
            return true;
        }
        catch (Exception exception)
        {
            Log($"ページを開けませんでした: {exception.Message}");
            return false;
        }
    }

    private async void Capture_Click(object sender, RoutedEventArgs e) =>
        await RunCaptureAsync(CaptureButton, "キャプチャ停止", true, async (directory, interval, threshold, sampleCount) =>
        {
            await _captureService.RunAsync(WebView, directory!, interval, () => _isCapturing,
                () => CorrelationCheck.IsChecked == true, () => threshold,
                () => FullSamplingCheck.IsChecked == true, () => sampleCount);
            Log("キャプチャを終了しました。");
        });

    private async void VideoCapture_Click(object sender, RoutedEventArgs e) =>
        await RunCaptureAsync(VideoCaptureButton, "自動キャプチャ停止", true, async (directory, interval, threshold, sampleCount) =>
        {
            var savedCount = await _videoCaptureService.RunAsync(WebView, x => x.Save(directory!), interval, threshold,
                FullSamplingCheck.IsChecked == true, sampleCount, () => _isCapturing, Log);
            Log($"自動キャプチャを{(_isCapturing ? "完了" : "中止")}しました: {savedCount}枚保存");
        });

    /// <summary>キャプチャを開始する。実行中に同じボタンが押された場合は停止する。</summary>
    /// <param name="savesImages">false の場合は保存先のフォルダを作らず、capture には null を渡す</param>
    private async Task RunCaptureAsync(Button button, string stopText, bool savesImages, Func<string?, int, double, int, Task> capture)
    {
        if (_captureActive)
        {
            _isCapturing = false;
            button.IsEnabled = false;
            button.Content = "停止中...";
            return;
        }

        if (!TryReadCaptureSettings(out var interval, out var threshold, out var sampleCount))
            return;
        var startText = button.Content;
        try
        {
            _captureDirectory = savesImages ? WebCaptureService.ResolveDirectory(OutputBox.Text) : null;
            _captureActive = true;
            _isCapturing = true;
            CaptureSettingsPanel.IsEnabled = false;
            CaptureButton.IsEnabled = VideoCaptureButton.IsEnabled = VideoRegisterButton.IsEnabled = false;
            button.IsEnabled = true;
            button.Content = stopText;
            Log($"キャプチャ開始: {_captureDirectory ?? "画像は保存しません"}");
            await capture(_captureDirectory, interval, threshold, sampleCount);
        }
        catch (Exception exception)
        {
            Log($"キャプチャに失敗しました: {exception.Message}");
        }
        finally
        {
            _isCapturing = false;
            _captureActive = false;
            _captureDirectory = null;
            CaptureSettingsPanel.IsEnabled = true;
            CaptureButton.IsEnabled = VideoCaptureButton.IsEnabled = VideoRegisterButton.IsEnabled = true;
            button.Content = startText;
        }
    }

    private async void ForceCapture_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = _captureDirectory ?? WebCaptureService.ResolveDirectory(OutputBox.Text);
            await _captureService.SaveCurrentAsync(WebView, directory);
            Log($"強制キャプチャ保存: {directory}");
        }
        catch (Exception exception)
        {
            Log($"強制キャプチャに失敗しました: {exception.Message}");
        }
    }

    private async void Extract_Click(object sender, RoutedEventArgs e)
    {
        if (!BeginWork()) return;
        try
        {
            var bytes = await _captureService.CaptureAsync(WebView);
            var text = await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes);
                return new OcrService().ExtractTextFromImageSnippingToolOcr(stream);
            });
            foreach (var ending in ExtractedMessage.ContinuousLineEndStrings.Keys)
                text = text.Replace(ending + Environment.NewLine, ending);
            text = text.Replace(Environment.NewLine + "(", "(").Replace(" ", "").Replace("·", "・");
            AppendResult(text);
            Log("表示画面のテキストを抽出しました。");
        }
        catch (Exception exception)
        {
            Log($"テキスト抽出に失敗しました: {exception.GetBaseException().Message}");
        }
        finally { EndWork(); }
    }

    private async void FolderOcr_Click(object sender, RoutedEventArgs e)
    {
        var folder = SelectFolder("テキスト抽出する画像フォルダを選択してください");
        if (folder == null || !BeginWork()) return;
        try
        {
            var progress = new Progress<string>(Log);
            var texts = await Task.Run(() =>
            {
                var ocr = new OcrService();
                var results = new List<string>();
                foreach (var path in Directory.EnumerateFiles(folder, "*.png"))
                {
                    ((IProgress<string>)progress).Report($"処理中: {path}");
                    results.Add(ocr.ExtractTextFromImageSnippingToolOcr(path));
                }
                return results;
            });
            foreach (var text in texts) AppendResult(text);
            Log($"画像フォルダのテキスト抽出完了: {texts.Count}件");
        }
        catch (Exception exception)
        {
            Log($"画像フォルダのテキスト抽出に失敗しました: {exception.GetBaseException().Message}");
        }
        finally { EndWork(); }
    }

    private async void Skill_Click(object sender, RoutedEventArgs e)
    {
        var folder = SelectFolder("スキル画像のフォルダを選択してください");
        if (folder == null) return;
        var dialog = new OpenFileDialog { Filter = "SQLite Database|*.sqlite3;*.db;*.sqlite|All Files|*.*", Title = "登録先の既存スキルDBを選択してください", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || !BeginWork()) return;
        var databasePath = dialog.FileName;
        try
        {
            var progress = new Progress<string>(Log);
            var names = await Task.Run(() =>
            {
                var result = new List<string>();
                foreach (var path in Directory.EnumerateFiles(folder, "*.png"))
                {
                    ((IProgress<string>)progress).Report($"処理中: {path}");
                    if (!SkillInfoExtractor.ExaminesIsSkillInfoImage(path))
                    {
                        ((IProgress<string>)progress).Report("スキル画像ではないためスキップしました。");
                        continue;
                    }
                    var skills = SkillInfoExtractor.ExtractSKillInfos(path);
                    SkillInfoExtractor.AddSkillRowsToSqlite3Db(skills, databasePath);
                    result.AddRange(skills.Select(skill => skill.name));
                }
                return result;
            });
            ResultBox.Text = string.Join(Environment.NewLine, names);
            Log($"スキル登録処理完了: {names.Count}件検出（既存スキルを含む）");
        }
        catch (Exception exception)
        {
            Log($"スキル登録に失敗しました: {exception.Message}");
        }
        finally { EndWork(); }
    }

    private async void Hero_Click(object sender, RoutedEventArgs e)
    {
        var folder = SelectFolder("キャプチャ画像のフォルダを選択してください");
        if (folder == null || SelectDatabases() is not var (heroDbPath, skillDbPath)) return;
        if (!BeginWork()) return;
        try
        {
            // 二つ名とスキルは前後の画像から読み取るので、表示順（ファイル名の順）に処理する
            var images = Directory.GetFiles(folder, "*.png").Order(StringComparer.OrdinalIgnoreCase).Select(x => (ImageSource)x).ToList();
            await RegisterAsync(images, heroDbPath, skillDbPath);
        }
        catch (Exception exception)
        {
            Log($"画像フォルダを読み込めませんでした: {exception.Message}");
        }
        finally { EndWork(); }
    }

    private async void VideoRegister_Click(object sender, RoutedEventArgs e)
    {
        if (_captureActive)
        {
            // 実行中なので停止するだけ。登録は、キャプチャを始めたときの呼び出しが続けて行う
            await CaptureVideoAsync([]);
            return;
        }
        if (_isBusy || SelectDatabases() is not var (heroDbPath, skillDbPath)) return;
        // キャプチャした画像はメモリ上にしかないので、ほかの処理と重なって登録できなくなることがないようにする
        if (!BeginWork()) return;
        try
        {
            // 入力したURLをまだ開いていなければ開く。ページ内のリンクから動画を選んだ場合は、表示中の動画を使う
            if (UrlBox.Text.Trim() != _navigatedUrl && !await NavigateAsync()) return;
            var images = new List<ImageSource>();
            if (await CaptureVideoAsync(images))
                await RegisterAsync(images.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList(), heroDbPath, skillDbPath);
        }
        finally { EndWork(); }
    }

    /// <summary>動画の画像をメモリ上に集める。デバッグ用の設定が有効な場合だけ、フォルダにも保存する。</summary>
    /// <returns>最後までキャプチャできた場合は true。</returns>
    private async Task<bool> CaptureVideoAsync(List<ImageSource> images)
    {
        var isCompleted = false;
        var savesImages = SaveImagesCheck.IsChecked == true;
        await RunCaptureAsync(VideoRegisterButton, "自動キャプチャ停止", savesImages, async (outputDirectory, interval, threshold, sampleCount) =>
        {
            // 以前のキャプチャ画像が混ざらないように、毎回新しいフォルダに保存する
            var directory = outputDirectory is null ? null : Path.Combine(outputDirectory, $"video-{DateTime.Now:yyyyMMdd-HHmmss}");
            var count = await _videoCaptureService.RunAsync(WebView, image =>
            {
                images.Add(image);
                if (directory != null)
                    image.Save(directory);
            }, interval, threshold, FullSamplingCheck.IsChecked == true, sampleCount, () => _isCapturing, Log);
            Log($"自動キャプチャを{(_isCapturing ? "完了" : "中止")}しました: {count}枚{(directory is null ? "" : $"（保存先: {directory}）")}");
            isCompleted = _isCapturing;
        });
        return isCompleted;
    }

    /// <summary>登録先の英雄DBを選ぶ。スキルDBは同じフォルダから探し、なければ選んでもらう。</summary>
    private (string HeroDbPath, string? SkillDbPath)? SelectDatabases()
    {
        const string filter = "SQLite Database|*.sqlite3;*.db;*.sqlite|All Files|*.*";
        var heroDialog = new OpenFileDialog { Filter = filter, Title = "登録先の既存英雄DBを選択してください", CheckFileExists = true };
        if (heroDialog.ShowDialog(this) != true) return null;
        var skillDbPath = Path.Combine(Path.GetDirectoryName(heroDialog.FileName)!, HeroReferenceData.SkillsFileName);
        if (!File.Exists(skillDbPath))
        {
            var skillDialog = new OpenFileDialog { Filter = filter, Title = "登録先の既存スキルDBを選択してください", CheckFileExists = true };
            if (skillDialog.ShowDialog(this) != true) return null;
            skillDbPath = skillDialog.FileName;
        }
        return (heroDialog.FileName, skillDbPath);
    }

    /// <param name="images">表示順に並んだ画像</param>
    private async Task RegisterAsync(IReadOnlyList<ImageSource> images, string heroDbPath, string? skillDbPath)
    {
        try
        {
            Log($"英雄DB: {heroDbPath}");
            Log($"スキルDB: {skillDbPath}");
            IProgress<string> progress = new Progress<string>(Log);
            var result = await Task.Run(() => HeroSkillRegistrar.Register(images, heroDbPath, skillDbPath, progress.Report));
            var sections = result.Details.ToList();
            if (result.Messages.Count > 0)
                sections.Insert(0, string.Join(Environment.NewLine, result.Messages.Select(x => $"・{x}").Prepend("【確認してください】")));
            ResultBox.Text = string.Join(Environment.NewLine + Environment.NewLine, sections);
            Log($"登録処理完了: 英雄{result.AddedHeroCount}件登録、{result.FilledHeroCount}件追記、スキル{result.AddedSkillCount}件登録"
                + (result.Messages.Count > 0 ? $"。確認してほしい点が{result.Messages.Count}件あります（右の欄に表示）" : ""));
        }
        catch (Exception exception)
        {
            Log($"登録に失敗しました: {exception.Message}");
        }
    }

    private void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var folder = SelectFolder("キャプチャ画像の保存先を選択してください");
        if (folder != null) OutputBox.Text = folder;
    }

    private string? SelectFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    private bool TryReadCaptureSettings(out int interval, out double threshold, out int sampleCount)
    {
        var validInterval = int.TryParse(IntervalBox.Text, out interval) && interval > 0;
        var validThreshold = double.TryParse(ThresholdBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out threshold)
            && double.IsFinite(threshold) && threshold >= 0 && threshold <= 1;
        var validSampleCount = int.TryParse(SampleCountBox.Text, out sampleCount) && sampleCount > 0;
        if (validInterval && validThreshold && validSampleCount) return true;
        Log("キャプチャ設定を確認してください。間隔とサンプル数は正の整数、しきい値は0〜1です。");
        return false;
    }

    private bool BeginWork()
    {
        if (_isBusy) return false;
        _isBusy = true;
        ExtractButton.IsEnabled = FolderOcrButton.IsEnabled = SkillButton.IsEnabled = HeroButton.IsEnabled = false;
        return true;
    }

    private void EndWork()
    {
        _isBusy = false;
        ExtractButton.IsEnabled = FolderOcrButton.IsEnabled = SkillButton.IsEnabled = HeroButton.IsEnabled = true;
    }

    private void AppendResult(string text)
    {
        if (ResultBox.Text.Length > 0) ResultBox.AppendText(Environment.NewLine + Environment.NewLine + "====================" + Environment.NewLine + Environment.NewLine);
        ResultBox.AppendText(text);
    }

    private void Log(string message)
    {
        LogBox.AppendText(message + Environment.NewLine);
        LogBox.ScrollToEnd();
    }

    private void LoadSettings()
    {
        var legacyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FehDialogExtractor", "user-settings.json");
        var path = File.Exists(_settingsPath) ? _settingsPath : legacyPath;
        var settings = new UserSettings();
        try
        {
            if (File.Exists(path))
                settings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path)) ?? throw new InvalidDataException("設定が空です。");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _settingsLoadFailed = true;
            Log($"設定の読込に失敗しました。既存の設定を保護するため今回は保存しません: {exception.Message}");
        }
        UrlBox.Text = string.IsNullOrWhiteSpace(settings.UrlText) ? DefaultUrl : settings.UrlText;
        OutputBox.Text = settings.CaptureOutputDirectory ?? string.Empty;
        IntervalBox.Text = (settings.CaptureIntervalMilliseconds > 0 ? settings.CaptureIntervalMilliseconds : 500).ToString(CultureInfo.CurrentCulture);
        CorrelationCheck.IsChecked = settings.IsCaptureCorrelationEnabled ?? true;
        FullSamplingCheck.IsChecked = settings.IsCaptureFullPixelSampling ?? false;
        ThresholdBox.Text = (settings.CaptureCorrelationThreshold ?? 0.925).ToString(CultureInfo.CurrentCulture);
        SampleCountBox.Text = (settings.CaptureTargetSampleCount ?? 4096).ToString(CultureInfo.CurrentCulture);
        SaveImagesCheck.IsChecked = settings.IsCaptureImageSavingEnabled ?? false;
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_captureActive || _isBusy)
        {
            e.Cancel = true;
            Log("処理中は終了できません。キャプチャを停止し、処理の完了を待ってください。");
            return;
        }
        if (_settingsLoadFailed)
            return;
        if (!TryReadCaptureSettings(out var interval, out var threshold, out var sampleCount))
        {
            e.Cancel = true;
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var settings = new UserSettings
            {
                UrlText = UrlBox.Text,
                CaptureOutputDirectory = OutputBox.Text,
                CaptureIntervalMilliseconds = interval,
                IsCaptureCorrelationEnabled = CorrelationCheck.IsChecked,
                IsCaptureFullPixelSampling = FullSamplingCheck.IsChecked,
                CaptureCorrelationThreshold = threshold,
                CaptureTargetSampleCount = sampleCount,
                IsCaptureImageSavingEnabled = SaveImagesCheck.IsChecked,
            };
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            e.Cancel = true;
            Log($"設定の保存に失敗しました: {exception.Message}");
        }
    }

    private sealed class UserSettings
    {
        public string? UrlText { get; set; }
        public string? CaptureOutputDirectory { get; set; }
        public int CaptureIntervalMilliseconds { get; set; } = 500;
        public bool? IsCaptureCorrelationEnabled { get; set; }
        public bool? IsCaptureFullPixelSampling { get; set; }
        public double? CaptureCorrelationThreshold { get; set; }
        public int? CaptureTargetSampleCount { get; set; }
        public bool? IsCaptureImageSavingEnabled { get; set; }
    }
}
