using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FehOcr.Common;

/// <summary>
/// 背景が動き続けていても、決まった位置に大きな文字が止まって表示されている場面を1枚ずつ選ぶ。
/// 「魔器英雄 参戦!」や光の粒が舞う紹介画像は、画面全体を比べる <see cref="StableFrameSelector"/> では選ばれない。
/// </summary>
/// <param name="top">文字の帯の上端。画面の高さに対する割合（%）。帯の高さは10%</param>
internal sealed class TitleFrameSelector(int top)
{
    /// <summary>「魔器英雄」などの種類が表示される位置。</summary>
    public const int KindTop = 38;

    /// <summary>紹介画像の名前が表示される位置。</summary>
    public const int NameTop = 63;

    private const int Width = 160;
    private const int Height = 32;

    // 種類の文字が表示された場面の輪郭の強さは、暗い背景では120、明るい背景では50ほどになる
    private const double MinStrength = 40;

    // 文字の輪郭は動かないので、背景が動いていてもある程度は一致する
    private const double MinCorrelation = 0.4;

    // 動きの激しい場面でも、偶然1回だけ一致することがある
    private const int MinMatchCount = 2;

    private byte[]? _previousEdges;
    private int _matchCount;
    private (CapturedFrame Frame, double Strength)? _best;
    private (CapturedFrame Frame, double Strength)? _previous;

    /// <returns>文字の表示が終わり、その場面を保存すべき場合は、文字が最もはっきりしたフレーム。それ以外は null。</returns>
    public CapturedFrame? Add(CapturedFrame frame)
    {
        var (edges, strength) = GetEdges(frame.Bytes, top);
        return Add(frame, edges, strength);
    }

    internal CapturedFrame? Add(CapturedFrame frame, byte[] edges, double strength)
    {
        var isContinued = strength >= MinStrength && _previous is { } previous && previous.Strength >= MinStrength
            && WebCaptureService.CalculateCorrelation(_previousEdges!, edges, true, 0) >= MinCorrelation;
        CapturedFrame? completed = null;
        if (isContinued)
        {
            _matchCount++;
            _best ??= _previous;
            if (strength > _best!.Value.Strength)
                _best = (frame, strength);
        }
        else
        {
            completed = Complete();
        }
        _previous = (frame, strength);
        _previousEdges = edges;
        return completed;
    }

    public CapturedFrame? Complete()
    {
        var completed = _matchCount >= MinMatchCount ? _best?.Frame : null;
        Reset();
        return completed;
    }

    /// <summary>表示中の文字を保存済みとして扱う。</summary>
    public void Reset()
    {
        _best = null;
        _matchCount = 0;
        _previous = null;
    }

    internal static (byte[] Edges, double Strength) GetEdges(byte[] bytes, int top)
    {
        using var stream = new MemoryStream(bytes);
        BitmapSource source = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        source = new CroppedBitmap(source, new Int32Rect(source.PixelWidth / 20, source.PixelHeight * top / 100,
            source.PixelWidth * 9 / 10, Math.Max(1, source.PixelHeight / 10)));
        source = new TransformedBitmap(source, new ScaleTransform((double)Width / source.PixelWidth, (double)Height / source.PixelHeight));
        var gray = new FormatConvertedBitmap(source, PixelFormats.Gray8, null, 0);
        var (width, height) = (gray.PixelWidth, gray.PixelHeight);
        var pixels = new byte[width * height];
        gray.CopyPixels(pixels, width, 0);

        var edges = new byte[pixels.Length];
        double sum = 0;
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var i = y * width + x;
                var edge = Math.Abs(pixels[i + 1] - pixels[i - 1]) + Math.Abs(pixels[i + width] - pixels[i - width]);
                edges[i] = (byte)Math.Min(edge / 2, 255);
                sum += edge;
            }
        }
        return (edges, sum / edges.Length);
    }
}
