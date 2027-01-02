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

    private async Task NavigateAsync()
    {
        try
        {
            var url = UrlBox.Text.Trim();
            if (string.IsNullOrEmpty(url))
                throw new ArgumentException("URLを入力してください。");
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url;
            await WebView.EnsureCoreWebView2Async();
            WebView.CoreWebView2.Navigate(url);
        }
        catch (Exception exception)
        {
            Log($"ページを開けませんでした: {exception.Message}");
        }
    }

    private async void Capture_Click(object sender, RoutedEventArgs e) =>
        await RunCaptureAsync(CaptureButton, "キャプチャ停止", async (directory, interval, threshold, sampleCount) =>
        {
            await _captureService.RunAsync(WebView, directory, interval, () => _isCapturing,
                () => CorrelationCheck.IsChecked == true, () => threshold,
                () => FullSamplingCheck.IsChecked == true, () => sampleCount);
            Log("キャプチャを終了しました。");
        });

    private async void VideoCapture_Click(object sender, RoutedEventArgs e) =>
        await RunCaptureAsync(VideoCaptureButton, "自動キャプチャ停止", async (directory, interval, threshold, sampleCount) =>
        {
            var savedCount = await _videoCaptureService.RunAsync(WebView, directory, interval, threshold,
                FullSamplingCheck.IsChecked == true, sampleCount, () => _isCapturing, Log);
            Log($"自動キャプチャを{(_isCapturing ? "完了" : "中止")}しました: {savedCount}枚保存");
        });

    /// <summary>キャプチャを開始する。実行中に同じボタンが押された場合は停止する。</summary>
    private async Task RunCaptureAsync(Button button, string stopText, Func<string, int, double, int, Task> capture)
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
            _captureDirectory = WebCaptureService.ResolveDirectory(OutputBox.Text);
            _captureActive = true;
            _isCapturing = true;
            CaptureSettingsPanel.IsEnabled = false;
            CaptureButton.IsEnabled = VideoCaptureButton.IsEnabled = false;
            button.IsEnabled = true;
            button.Content = stopText;
            Log($"キャプチャ開始: {_captureDirectory}");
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
            CaptureButton.IsEnabled = VideoCaptureButton.IsEnabled = true;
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
        var folder = SelectFolder("キャラクター紹介画像のフォルダを選択してください");
        if (folder == null) return;
        var dialog = new OpenFileDialog { Filter = "SQLite Database|*.sqlite3;*.db;*.sqlite|All Files|*.*", Title = "登録先の既存英雄DBを選択してください", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || !BeginWork()) return;
        var databasePath = dialog.FileName;
        try
        {
            IProgress<string> progress = new Progress<string>(Log);
            var (results, addedCount) = await Task.Run(() =>
            {
                var results = new List<string>();
                var addedCount = 0;
                using var classifier = new HeroIconClassifier();
                // 補正に使うDBは、登録先と同じフォルダから探す
                var referenceDirectory = Path.GetDirectoryName(databasePath)!;
                foreach (var name in new[] { HeroReferenceData.StaffFileName, HeroReferenceData.OriginalHeroesFileName })
                {
                    if (!File.Exists(Path.Combine(referenceDirectory, name)))
                        progress.Report($"{name} が登録先と同じフォルダにないため、これを使った補正は行いません。");
                }
                var referenceData = HeroReferenceData.Load(referenceDirectory);
                // 二つ名は直前の画像から読み取るので、表示順（ファイル名の順）に処理する
                var paths = Directory.GetFiles(folder, "*.png").Order(StringComparer.OrdinalIgnoreCase);
                foreach (var (imagePaths, extracted) in HeroInfoExtractor.ExtractHeroInfos(paths, classifier, referenceData))
                {
                    progress.Report($"処理しました: {string.Join("、", imagePaths)}");
                    var hero = extracted;
                    if (hero == null)
                    {
                        progress.Report("キャラクター紹介画像ではないためスキップしました。");
                        continue;
                    }
                    var notes = hero.Notes.ToList();
                    if (hero.Origins.Count == 0)
                    {
                        hero = hero with { Origins = HeroInfoExtractor.EstimateOriginsFromSqlite3Db(hero, databasePath) };
                        notes.Add(hero.Origins.Count == 0 ? "出典: 判定できませんでした" : "出典: 登録済みの同名・同CVの英雄から推定");
                    }
                    if (hero.Epithet == "")
                        notes.Add("二つ名: 直前の画像から読み取れませんでした（登録済みかどうかはイラストレーターで判定）");
                    var (registered, sameTypeHeroes) = HeroInfoExtractor.FindRegisteredHero(hero, databasePath);
                    string status;
                    if (hero.WeaponType == "" || hero.MoveType == "")
                        status = "未登録（アイコンを判定できませんでした）";
                    else if (!hero.IsNameReliable)
                        status = "未登録（名前を確実に読み取れませんでした）";
                    else if (HeroInfoExtractor.AddHeroToSqlite3Db(hero, databasePath))
                    {
                        status = "登録";
                        if (sameTypeHeroes.Count > 0)
                            notes.Add($"重複の確認: 名前・武器種・移動タイプが同じ英雄がいます（{string.Join("、", sameTypeHeroes.Select(x => $"{x.Name}「{x.Epithet}」"))}）");
                        addedCount++;
                    }
                    else
                    {
                        status = $"登録済みのためスキップ（{registered?.Name}）";
                        if (registered != null && hero.Epithet != "" && registered.Epithet != hero.Epithet)
                            notes.Add($"二つ名: 登録済みの表記は「{registered.Epithet}」");
                    }
                    progress.Report($"{hero.Name}: {status}");
                    results.Add(string.Join(Environment.NewLine, (string[])[
                        $"{hero.Name}: {status}",
                        $"画像: {string.Join("、", imagePaths.Select(Path.GetFileName))}",
                        $"二つ名: {hero.Epithet}",
                        $"シーズン: {hero.SeasonalKind}{hero.Season}",
                        $"出典: {string.Join("、", hero.Origins)}",
                        $"属性: {hero.Color}",
                        $"武器種: {hero.WeaponType}",
                        $"移動タイプ: {hero.MoveType}",
                        $"CV: {string.Join("、", hero.Cvs)}",
                        $"イラスト: {string.Join("、", hero.Illustrators)}",
                        .. notes.Select(x => $"※ {x}")]));
                }
                return (results, addedCount);
            });
            ResultBox.Text = string.Join(Environment.NewLine + Environment.NewLine, results);
            Log($"英雄登録処理完了: {results.Count}件検出、{addedCount}件登録");
        }
        catch (Exception exception)
        {
            Log($"英雄登録に失敗しました: {exception.Message}");
        }
        finally { EndWork(); }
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
    }
}
