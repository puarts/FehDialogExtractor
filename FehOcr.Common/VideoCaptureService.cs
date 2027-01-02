using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;

namespace FehOcr.Common;

/// <summary>
/// ページ内の動画を一定間隔で送りながら、場面ごとに1枚ずつ取り出す。
/// 画面ではなく動画のフレームを直接取り出すため、表示サイズや再生ボタンの影響を受けない。
/// </summary>
public sealed class VideoCaptureService
{
    private static readonly TimeSpan s_adTimeout = TimeSpan.FromMinutes(3);

    private static readonly JsonSerializerOptions s_jsonOptions = new() { PropertyNameCaseInsensitive = true };

    // 広告の表示中は広告の映像が同じ video 要素で再生されるため、広告が終わるまで待つ
    private const string Script = """
        const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
        const getPlayer = () => document.getElementById('movie_player');
        const getVideo = () => document.querySelector('#movie_player video') ?? document.querySelector('video');
        const isAd = () => getPlayer()?.classList.contains('ad-showing') ?? false;
        const getVideoId = () => getPlayer()?.getVideoData?.()?.video_id ?? '';

        const checkReady = async () => {
            const video = getVideo();
            if (isAd()) {
                if (video?.paused) await video.play().catch(() => {});
                return { state: 'ad' };
            }
            if (!video || video.readyState < 1 || !video.videoWidth) return { state: 'loading' };
            return { state: 'ready', duration: Number.isFinite(video.duration) ? video.duration : 0, videoId: getVideoId() };
        };

        // 自動では表示サイズに合わせた低い画質が選ばれるので、1080pを指定する
        const begin = async () => {
            const player = getPlayer(), video = getVideo();
            const original = { time: video.currentTime, muted: video.muted, paused: video.paused };
            video.muted = true;
            video.pause();
            const levels = (player?.getAvailableQualityLevels?.() ?? []).filter(x => x !== 'auto');
            const level = levels.includes('hd1080') ? 'hd1080' : levels[0];
            if (level) player.setPlaybackQualityRange?.(level, level);
            return { ...original, level: level ?? '' };
        };

        // 画質の切り替え直後は別の時刻や低解像度のフレームが残るため、時刻と解像度が揃うまで待つ
        const grab = async (time, level) => {
            const minHeights = { hd1080: 1080, hd720: 720, large: 480, medium: 360, small: 240 };
            const minHeight = (minHeights[level] ?? 0) * 0.95;
            const deadline = performance.now() + 15000;
            let video;
            for (;;) {
                if (isAd()) return { state: 'ad' };
                video = getVideo();
                if (!video) return { state: 'loading' };
                if (!video.paused) video.pause();
                if (Math.abs(video.currentTime - time) > 0.05) video.currentTime = time;
                for (let i = 0; i < 100 && (video.seeking || video.readyState < 2); i++) await sleep(10);
                const isAtTime = !video.seeking && video.readyState >= 2 && Math.abs(video.currentTime - time) <= 0.05;
                // 横長の映画サイズなどは高さが規定より小さいので、幅からも判定する
                const isSharp = Math.min(video.videoWidth, video.videoHeight) >= minHeight
                    || Math.max(video.videoWidth, video.videoHeight) >= minHeight * 16 / 9;
                if (isAtTime && isSharp) break;
                if (performance.now() > deadline) {
                    if (isAtTime) break;
                    return { state: 'timeout' };
                }
                await sleep(50);
            }
            const canvas = document.createElement('canvas');
            canvas.width = video.videoWidth;
            canvas.height = video.videoHeight;
            canvas.getContext('2d').drawImage(video, 0, 0);
            return {
                state: 'ready', videoId: getVideoId(), width: canvas.width, height: canvas.height,
                image: canvas.toDataURL('image/png').split(',')[1],
            };
        };

        const restore = async (time, muted, paused) => {
            const video = getVideo();
            if (!video || isAd()) return {};
            video.currentTime = time;
            video.muted = muted;
            if (!paused) await video.play().catch(() => {});
            return {};
        };
        """;

    private sealed record PageState(string State, double Duration, string? VideoId, int Width, int Height, string? Image);

    private sealed record OriginalState(double Time, bool Muted, bool Paused, string Level);

    /// <param name="intervalMilliseconds">調べる間隔（動画内の時間）</param>
    /// <param name="onCaptured">取り出した画像を受け取る処理。表示順に呼ばれるとは限らないが、名前の順に並べると表示順になる</param>
    /// <returns>取り出した枚数</returns>
    public async Task<int> RunAsync(WebView2 webView, Action<ImageSource> onCaptured, int intervalMilliseconds, double threshold,
        bool fullSampling, int sampleCount, Func<bool> isRunning, Action<string> log)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(intervalMilliseconds, 1);
        await webView.EnsureCoreWebView2Async();

        var page = await WaitUntilReadyAsync(webView, isRunning, log);
        if (page == null)
            return 0;
        if (page.Duration <= 0)
            throw new InvalidOperationException("動画の長さを取得できませんでした。ライブ配信には対応していません。");

        var original = await EvaluateAsync<OriginalState>(webView, "begin()");
        try
        {
            return await CaptureScenesAsync(webView, onCaptured, page, original.Level, intervalMilliseconds,
                threshold, fullSampling, sampleCount, isRunning, log);
        }
        finally
        {
            try
            {
                await EvaluateAsync<JsonElement>(webView, string.Create(CultureInfo.InvariantCulture,
                    $"restore({original.Time}, {ToJs(original.Muted)}, {ToJs(original.Paused)})"));
            }
            catch (Exception exception)
            {
                log($"動画を元の位置に戻せませんでした: {exception.Message}");
            }
        }
    }

    private static async Task<int> CaptureScenesAsync(WebView2 webView, Action<ImageSource> onCaptured, PageState page, string level,
        int intervalMilliseconds, double threshold, bool fullSampling, int sampleCount, Func<bool> isRunning, Action<string> log)
    {
        var selector = new StableFrameSelector();
        TitleFrameSelector[] titleSelectors = [new(TitleFrameSelector.KindTop), new(TitleFrameSelector.NameTop)];
        var capturedNames = new HashSet<string>();
        var reportedPercent = 0;
        var size = (Width: 0, Height: 0);

        void Capture(CapturedFrame? frame)
        {
            if (frame != null && capturedNames.Add(frame.Name))
                onCaptured(frame.ToImage());
        }

        // 誤差が溜まらないように、時刻は毎回ミリ秒の整数から計算する
        for (long position = 0; position < page.Duration * 1000 && isRunning(); position += intervalMilliseconds)
        {
            var frame = await GrabAsync(webView, position / 1000.0, level, isRunning, log);
            if (frame == null)
                break;
            if (frame.VideoId != page.VideoId)
                throw new InvalidOperationException("キャプチャ中に別の動画へ切り替わりました。");
            if (size != (frame.Width, frame.Height))
            {
                size = (frame.Width, frame.Height);
                log($"動画の解像度: {size.Width}x{size.Height}");
            }

            var name = GetFrameName(page.VideoId, position);
            var image = frame.Image!;
            var captured = await Task.Run(() => WebCaptureService.CreateFrame(Convert.FromBase64String(image), name));
            var stable = selector.Add(captured, threshold, fullSampling, sampleCount);
            Capture(stable);
            // 静止した場面として取り出せた文字は、もう一度取り出さない
            foreach (var titleSelector in titleSelectors)
            {
                if (stable != null)
                    titleSelector.Reset();
                Capture(await Task.Run(() => titleSelector.Add(captured)));
            }

            var percent = (int)(position / (page.Duration * 1000) * 10) * 10;
            if (percent > reportedPercent)
            {
                reportedPercent = percent;
                log($"自動キャプチャ: {percent}%（{capturedNames.Count}枚）");
            }
        }
        var last = selector.Complete();
        Capture(last);
        foreach (var titleSelector in last == null ? titleSelectors : [])
            Capture(titleSelector.Complete());
        return capturedNames.Count;
    }

    internal static string GetFrameName(string? videoId, long positionMilliseconds)
    {
        var position = TimeSpan.FromMilliseconds(positionMilliseconds);
        var prefix = string.IsNullOrEmpty(videoId) ? "video" : videoId;
        return $"{prefix}-{(int)position.TotalHours:00}-{position:mm\\-ss\\-fff}";
    }

    private static async Task<PageState?> GrabAsync(
        WebView2 webView, double time, string level, Func<bool> isRunning, Action<string> log)
    {
        // 動画の途中にも広告が入ることがあるので、終わってから同じ位置を取り直す
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var frame = await EvaluateAsync<PageState>(webView, string.Create(CultureInfo.InvariantCulture,
                $"grab({time}, {JsonSerializer.Serialize(level)})"));
            if (frame.State == "ready")
                return frame;
            if (await WaitUntilReadyAsync(webView, isRunning, log) == null)
                return null;
        }
        throw new TimeoutException($"{time:0.0}秒の映像を取得できませんでした。");
    }

    /// <returns>中止された場合は null。</returns>
    private static async Task<PageState?> WaitUntilReadyAsync(WebView2 webView, Func<bool> isRunning, Action<string> log)
    {
        var loadingDeadline = DateTime.UtcNow.AddSeconds(20);
        var adDeadline = DateTime.UtcNow + s_adTimeout;
        var isAdReported = false;
        while (isRunning())
        {
            var page = await EvaluateAsync<PageState>(webView, "checkReady()");
            if (page.State == "ready")
                return page;
            if (page.State == "ad")
            {
                if (!isAdReported)
                    log("広告が終わるのを待っています。スキップできる場合は画面で操作してください。");
                isAdReported = true;
                loadingDeadline = DateTime.UtcNow.AddSeconds(20);
                if (DateTime.UtcNow > adDeadline)
                    throw new TimeoutException("広告が終わりませんでした。");
            }
            else if (DateTime.UtcNow > loadingDeadline)
            {
                throw new InvalidOperationException("ページ内に再生できる動画が見つかりませんでした。");
            }
            await Task.Delay(500);
        }
        return null;
    }

    // ExecuteScriptAsync は Promise の完了を待たないため、DevTools プロトコルで実行する
    private static async Task<T> EvaluateAsync<T>(WebView2 webView, string expression)
    {
        var parameters = JsonSerializer.Serialize(new
        {
            expression = $"(async () => {{ {Script}\nreturn await {expression}; }})()",
            awaitPromise = true,
            returnByValue = true,
        });
        var json = await webView.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", parameters);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("exceptionDetails", out var details))
        {
            var message = details.TryGetProperty("exception", out var exception) && exception.TryGetProperty("description", out var description)
                ? description.GetString()
                : details.GetProperty("text").GetString();
            throw new InvalidOperationException($"ページ内の処理に失敗しました: {message}");
        }
        return document.RootElement.GetProperty("result").GetProperty("value").Deserialize<T>(s_jsonOptions)
            ?? throw new InvalidOperationException("ページから結果を取得できませんでした。");
    }

    private static string ToJs(bool value) => value ? "true" : "false";
}
