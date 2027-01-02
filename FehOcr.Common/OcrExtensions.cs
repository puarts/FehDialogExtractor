using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SnippingToolOcr;

namespace FehOcr.Common;

/// <summary>
/// メモリ上の画像をそのままOCRする。SnippingToolOcr の公開メソッドはファイルを経由するものしかなく
/// （DataUrlToText も test-decode.png を書き出す）、呼ぶたびにモデルを読み込んで解放しないため、
/// 1回につき約100MBずつメモリが増える。ここでは読み込んだモデルを使い回し、結果も解放する。
/// 単語ごとの結果（Words）は使わないので空にする。
/// </summary>
public static class OcrExtensions
{
    // SnippingToolOcr の Ocr クラスと同じ値
    private const string ModelPath = "oneocr.onemodel";
    private const string ModelKey = "kj)TGtrK>f]b[Piow.gU+nC@s\"\"\"\"\"\"4";
    private const long MaxLineCount = 1000;

    private static readonly Lock s_lock = new();
    private static (long Pipeline, long Options)? s_engine;

    public static Line[] ConvertToText(this Ocr ocr, ImageSource image)
    {
        using var bitmap = image.OpenBitmap();
        return ocr.ConvertToText(bitmap);
    }

    /// <param name="ocr">作成時に、必要なDLLとモデルを実行フォルダに用意する</param>
    public static Line[] ConvertToText(this Ocr ocr, Bitmap image)
    {
        if (!ocr.IsAvailable)
            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

        // Ocr.ConvertToText(string) と同じ形式に変換する
        using var converted = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(converted))
            graphics.DrawImage(image, 0, 0, image.Width, image.Height);

        var data = converted.LockBits(new Rectangle(Point.Empty, converted.Size), ImageLockMode.ReadOnly, converted.PixelFormat);
        try
        {
            var input = new NativeImage { Type = 3, Columns = data.Width, Rows = data.Height, Step = data.Stride, Data = data.Scan0 };
            lock (s_lock)
                return Run(input);
        }
        finally
        {
            converted.UnlockBits(data);
        }
    }

    private static Line[] Run(NativeImage image)
    {
        var (pipeline, options) = s_engine ??= CreateEngine();
        Check(RunOcrPipeline(pipeline, ref image, options, out var result), nameof(RunOcrPipeline));
        try
        {
            Check(GetOcrLineCount(result, out var lineCount), nameof(GetOcrLineCount));
            var lines = new List<Line>();
            for (long i = 0; i < lineCount; i++)
            {
                if (GetOcrLine(result, i, out var line) != 0 || line == 0 || GetOcrLineContent(line, out var text) != 0)
                    continue;
                Check(GetOcrLineBoundingBox(line, out var boxPointer), nameof(GetOcrLineBoundingBox));
                var box = Marshal.PtrToStructure<NativeBox>(boxPointer);
                lines.Add(new Line
                {
                    Text = Marshal.PtrToStringUTF8(text),
                    X1 = box.X1, Y1 = box.Y1, X2 = box.X2, Y2 = box.Y2, X3 = box.X3, Y3 = box.Y3, X4 = box.X4, Y4 = box.Y4,
                    Words = [],
                });
            }
            return [.. lines];
        }
        finally
        {
            ReleaseOcrResult(result);
        }
    }

    private static (long Pipeline, long Options) CreateEngine()
    {
        Check(CreateOcrInitOptions(out var context), nameof(CreateOcrInitOptions));
        Check(OcrInitOptionsSetUseModelDelayLoad(context, 0), nameof(OcrInitOptionsSetUseModelDelayLoad));
        Check(CreateOcrPipeline(ModelPath, ModelKey, context, out var pipeline), nameof(CreateOcrPipeline));
        Check(CreateOcrProcessOptions(out var options), nameof(CreateOcrProcessOptions));
        Check(OcrProcessOptionsSetMaxRecognitionLineCount(options, MaxLineCount), nameof(OcrProcessOptionsSetMaxRecognitionLineCount));
        return (pipeline, options);
    }

    private static void Check(long result, string name)
    {
        if (result != 0)
            throw new InvalidOperationException($"OCRに失敗しました（{name}: {result}）");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeImage
    {
        public int Type;
        public int Columns;
        public int Rows;
        public int Reserved;
        public long Step;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBox
    {
        public float X1, Y1, X2, Y2, X3, Y3, X4, Y4;
    }

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long CreateOcrInitOptions(out long context);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long OcrInitOptionsSetUseModelDelayLoad(long context, byte flag);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern long CreateOcrPipeline(string modelPath, string key, long context, out long pipeline);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long CreateOcrProcessOptions(out long options);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long OcrProcessOptionsSetMaxRecognitionLineCount(long options, long count);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long RunOcrPipeline(long pipeline, ref NativeImage image, long options, out long result);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ReleaseOcrResult(long result);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long GetOcrLineCount(long result, out long count);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long GetOcrLine(long result, long index, out long line);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long GetOcrLineContent(long line, out IntPtr content);

    [DllImport("oneocr.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long GetOcrLineBoundingBox(long line, out IntPtr boundingBox);
}
