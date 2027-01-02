using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text.RegularExpressions;
using SnippingToolOcr;

namespace FehVideoOcr;

/// <summary>
/// キャラクター紹介画像の直前に表示される、二つ名の画像を読み取る。
/// 二つ名は必ず画面の下寄りに、右上がりの大きな文字で、1行または2行で表示される。
/// </summary>
internal static partial class HeroEpithetReader
{
    // 右上がりの文字はほかにもあるが（約-9度の「外伝ストーリー」など）、二つ名は-4.5～-7.5度ほどで表示される
    private const double MinAngle = -8.3;
    private const double MaxAngle = -3.5;

    // 切り出す範囲や大きさによって「最後」が「取後」になることがあるため、複数の条件で読んで多数決にする
    private static readonly float[] s_textHeights = [50, 90];
    private static readonly float[] s_angles = [0, 6.5f];

    /// <returns>読み取れた候補。二つ名の画像でない場合は空。多数決のため、同じ文字列も重複したまま返す。</returns>
    public static IReadOnlyList<string> Read(string imagePath, IReadOnlyList<Line> lines, Ocr ocr)
    {
        using var image = new Bitmap(imagePath);
        var epithetLines = lines.Where(x => IsEpithetLine(x, image.Size)).OrderBy(x => x.Y1).ToList();
        if (epithetLines.Count == 0)
            return [];

        var results = new List<string>();
        foreach (var textHeight in s_textHeights)
        {
            foreach (var angle in s_angles)
                results.Add(ReadCrop(image, epithetLines, textHeight, angle, ocr));
        }
        // 切り出すと読めない場合でも、画像全体の結果は使えることがある
        results.Add(JoinLines(epithetLines));
        return results.Where(x => x != "").ToList();
    }

    /// <summary>最も多く読まれた文字列を返す。</summary>
    public static string Vote(IEnumerable<string> candidates) => candidates
        .GroupBy(x => x)
        .OrderByDescending(x => x.Count())
        .Select(x => x.Key)
        .FirstOrDefault() ?? "";

    internal static bool IsEpithetLine(Line line, Size imageSize)
    {
        var angle = Math.Atan2(line.Y2 - line.Y1, line.X2 - line.X1) * 180 / Math.PI;
        var centerY = (line.Y1 + line.Y3) / 2 / imageSize.Height;
        var height = GetTextHeight(line) / imageSize.Height;
        return angle is > MinAngle and < MaxAngle
            && centerY is > 0.58f and < 0.78f
            && height > 0.05f
            && JapaneseRegex().IsMatch(line.Text);
    }

    private static string ReadCrop(Bitmap image, List<Line> lines, float textHeight, float angle, Ocr ocr)
    {
        var bounds = lines.Select(HeroInfoExtractor.GetBounds).Aggregate(RectangleF.Union);
        var scale = textHeight / lines.Average(GetTextHeight);
        var width = (int)(image.Width * scale);
        var height = (int)((bounds.Height + lines.Average(GetTextHeight)) * scale);
        using var crop = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(crop))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.TranslateTransform(width / 2f, height / 2f);
            graphics.RotateTransform(angle);
            graphics.ScaleTransform(scale, scale);
            graphics.TranslateTransform(-image.Width / 2f, -(bounds.Top + bounds.Height / 2));
            graphics.DrawImage(image, 0, 0, image.Width, image.Height);
        }

        var path = Path.Combine(Path.GetTempPath(), $"feh-epithet-{Guid.NewGuid():N}.png");
        try
        {
            crop.Save(path);
            // 背景の模様が小さな文字として読まれることがあるので、二つ名と同じ大きさの行だけを使う
            return JoinLines(ocr.ConvertToText(path)
                .Where(x => GetTextHeight(x) > textHeight * 0.6f && JapaneseRegex().IsMatch(x.Text)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static float GetTextHeight(Line line) => line.Y4 - line.Y1;

    private static string JoinLines(IEnumerable<Line> lines) =>
        string.Concat(lines.OrderBy(x => x.Y1).Select(x => Normalize(x.Text)));

    // DBでは「!」「?」は半角、「、」は全角で登録されている
    private static string Normalize(string text) =>
        SpaceRegex().Replace(text, "").Replace('！', '!').Replace('？', '?').Replace(',', '、').Replace('，', '、')
            // 「傭」はよく「備」と読まれるが、「備兵」という言葉はない
            .Replace("備兵", "傭兵");

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();

    [GeneratedRegex(@"[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}]")]
    private static partial Regex JapaneseRegex();
}
