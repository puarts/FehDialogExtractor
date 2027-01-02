using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using SnippingToolOcr;

namespace FehVideoOcr;

/// <summary>
/// 紹介画像のキャラクター名を読み直し、複数の結果から多数決で決める。
/// 名前は金色の装飾文字なので、画像に問題がなくても、背景の色が少し違うだけで「カミラ」が「カビンー」になることがある。
/// </summary>
internal static class HeroNameReader
{
    // CVの文字の高さを基準にした、CVの上端から名前の上までの範囲。狭いと端の文字を読めないことが多い
    private const float AreaHeightRatio = 4.6f;

    // CVの文字をこの高さ（ピクセル）に揃えて読む。大きさによって読み間違え方が変わる
    private static readonly float[] s_cvTextHeights = [30, 60];

    /// <summary>名前の部分だけを切り出して読む。多数決のため、同じ文字列も重複したまま返す。</summary>
    public static List<string> Read(string imagePath, RectangleF cvBounds, Ocr ocr)
    {
        using var image = new Bitmap(imagePath);
        var area = RectangleF.FromLTRB(0, Math.Max(0, cvBounds.Top - cvBounds.Height * AreaHeightRatio), image.Width, cvBounds.Top);
        var results = new List<string>();
        foreach (var textHeight in s_cvTextHeights)
        {
            var scale = textHeight / cvBounds.Height;
            if (FindNameLine(ReadArea(image, area, scale, ocr), area.Height * scale, textHeight) is { } line)
                results.Add(HeroInfoExtractor.Normalize(line.Text));
        }
        return results;
    }

    /// <summary>画像の一部を拡大・縮小して読む。結果の座標は、拡大・縮小した後のもの。</summary>
    public static IReadOnlyList<Line> ReadArea(Bitmap image, RectangleF area, float scale, Ocr ocr)
    {
        using var crop = new Bitmap(Math.Max(1, (int)(area.Width * scale)), Math.Max(1, (int)(area.Height * scale)));
        using (var graphics = Graphics.FromImage(crop))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(image, new RectangleF(PointF.Empty, crop.Size), area, GraphicsUnit.Pixel);
        }
        var path = Path.Combine(Path.GetTempPath(), $"feh-name-{Guid.NewGuid():N}.png");
        try
        {
            crop.Save(path);
            return ocr.ConvertToText(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>CVのすぐ上にある、CVより大きな文字の行を返す。</summary>
    public static Line? FindNameLine(IReadOnlyList<Line> lines, float cvTop, float cvHeight)
    {
        var candidates = lines
            .Select(x => (Line: x, Bounds: HeroInfoExtractor.GetBounds(x)))
            .Where(x => x.Bounds.Bottom <= cvTop && x.Bounds.Height > cvHeight * 1.2f && !string.IsNullOrWhiteSpace(x.Line.Text))
            .ToList();
        if (candidates.Count == 0)
            return null;
        // 名前の横のアイコンが別の行として読まれることがあるので、同じ高さにある行の中で最も長いものを選ぶ
        var lowest = candidates.MaxBy(x => x.Bounds.Bottom).Bounds;
        return candidates
            .Where(x => x.Bounds.Top < lowest.Top + lowest.Height / 2 && x.Bounds.Bottom > lowest.Top + lowest.Height / 2)
            .MaxBy(x => x.Bounds.Width).Line;
    }

    /// <param name="isKnown">原作キャラDBに登録されている名前かどうか</param>
    /// <returns>決めた名前と、その名前が読まれた回数。</returns>
    public static (string Name, int Count) Vote(IReadOnlyCollection<string> candidates, Func<string, bool> isKnown)
    {
        var groups = candidates.Where(x => x != "")
            .GroupBy(x => x)
            .Select(x => (Name: x.Key, Count: x.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();
        if (groups.Count == 0)
            return ("", 0);
        var top = groups[0];
        // 未登録の新キャラ「ヘイズルーン」を、途中まで読んだ「ヘイズ」と取り違えないように、長さが違う名前は優先しない
        var known = groups.FirstOrDefault(x => isKnown(x.Name)
            && (top.Count == 1 || Math.Abs(x.Name.Length - top.Name.Length) <= 1));
        return known.Name is null ? top : known;
    }
}
