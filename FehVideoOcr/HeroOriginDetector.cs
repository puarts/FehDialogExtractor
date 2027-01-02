using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text.RegularExpressions;
using SnippingToolOcr;

namespace FehVideoOcr;

/// <summary>
/// 画像上部の原作タイトルロゴから出典を判定する。
/// ロゴの副題は小さく「覚醒」が「党醒」になるなど正確には読めないため、既知の作品名との類似度で判定する。
/// </summary>
internal static partial class HeroOriginDetector
{
    private const double SimilarityThreshold = 0.5;

    // 拡大率によって読めたり読めなかったりするので、複数の結果を併用する
    private static readonly int[] s_subtitleScales = [3, 4];

    // DBの origin に入れる名前と、ロゴに書かれている文字
    private static readonly (string Origin, string Text)[] s_titles =
    [
        ("暗黒竜と光の剣", "暗黒竜と光の剣"),
        ("紋章の謎", "紋章の謎"),
        ("新・紋章の謎", "新紋章の謎"),
        ("聖戦の系譜", "聖戦の系譜"),
        ("トラキア776", "トラキア776"),
        ("封印の剣", "封印の剣"),
        ("烈火の剣", "烈火の剣"),
        ("聖魔の光石", "聖魔の光石"),
        ("蒼炎の軌跡", "蒼炎の軌跡"),
        ("暁の女神", "暁の女神"),
        ("覚醒", "覚醒"),
        ("風花雪月", "風花雪月"),
        ("エンゲージ", "エンゲージ"),
        ("ヒーローズ", "ヒーローズ"),
        ("シャドウズ", "シャドウズ"),
        ("幻影異聞録♯FE Encore", "幻影異聞録"),
        ("万紫千紅", "万紫千紅"),
    ];

    // 英字は数文字の一致では誤判定しやすいので、単語全体が一致した場合だけ採用する
    private static readonly (string Origin, string Word)[] s_latinTitles =
    [
        ("if", "if"),
        ("Echoes", "echoes"),
        ("エンゲージ", "engage"),
        ("ヒーローズ", "heroes"),
        ("シャドウズ", "shadows"),
    ];

    public static IReadOnlySet<string> KnownOrigins { get; } =
        s_titles.Concat(s_latinTitles).Select(x => x.Item1).Append("無双 風花雪月").ToHashSet();

    /// <param name="lines">画像全体のOCR結果</param>
    /// <param name="nameBounds">キャラクター名の範囲。ロゴはこれより十分上にある</param>
    /// <param name="expectedOrigins">キャラクターが登場する作品。ロゴだけでは決められない場合に使う</param>
    /// <returns>左のロゴから順に並べた出典。判定できない場合は空。</returns>
    public static IReadOnlyList<string> Detect(string imagePath, IReadOnlyList<Line> lines, RectangleF nameBounds, Ocr ocr,
        IReadOnlyCollection<string> expectedOrigins)
    {
        var headerLines = lines
            .Select(x => (x.Text, Bounds: HeroInfoExtractor.GetBounds(x)))
            .Where(x => x.Bounds.Bottom < nameBounds.Top * 0.3f)
            .ToList();
        using var image = new Bitmap(imagePath);

        var candidates = headerLines.Select(x => CreateCandidate([x.Text], x.Bounds, expectedOrigins)).ToList();
        // 「ファイアーエムブレム」の右下にある副題だけを拡大して読み直す
        foreach (var (_, bounds) in headerLines.Where(x => LogoRegex().IsMatch(x.Text)))
            candidates.Add(CreateCandidate(s_subtitleScales.SelectMany(scale => ReadSubtitle(image, bounds, scale, ocr)), bounds, expectedOrigins));

        // 1つのロゴからは、最も確かな1作品だけを採用する
        var found = new List<(string Origin, double Score, float CenterX)>();
        foreach (var candidate in candidates.Where(x => x.Origin != "").OrderByDescending(x => x.Score))
        {
            if (found.All(x => x.Origin != candidate.Origin
                && Math.Abs(x.CenterX - candidate.CenterX) > nameBounds.Height * 2))
                found.Add(candidate);
        }
        return found.OrderBy(x => x.CenterX).Select(x => x.Origin).ToList();
    }

    /// <summary>OCR結果に最も近い作品名を返す。決められない場合は空文字を返す。</summary>
    internal static (string Origin, double Score) FindTitle(
        IEnumerable<string> texts, IReadOnlyCollection<string>? expectedOrigins = null)
    {
        var lines = texts.ToList();
        foreach (var (origin, word) in s_latinTitles)
        {
            if (lines.Any(x => Regex.IsMatch(x, $"(?<![A-Za-z]){word}(?![A-Za-z])", RegexOptions.IgnoreCase)))
                return (origin, 1);
        }

        var normalized = lines.Select(x => SymbolRegex().Replace(x, "")).ToList();
        // 「新・紋章の謎」は「紋章の謎」も含むため、同点なら長い方を優先する
        var ranked = s_titles
            .Select(x => (x.Origin, x.Text.Length, Score: normalized.Select(line => GetSimilarity(line, x.Text)).DefaultIfEmpty(0).Max()))
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Length)
            .ToList();
        var (best, _, score) = ranked[0];
        if (score < SimilarityThreshold)
            return ("", score);
        // 「○○の剣」のように共通部分しか読めない場合は、キャラクターの登場作品で1つに決まるときだけ採用する
        if (score < 1 && ranked[1].Score >= score)
        {
            var expected = ranked.Where(x => x.Score >= score && expectedOrigins?.Contains(x.Origin) == true).ToList();
            if (expected.Count != 1)
                return ("", score);
            best = expected[0].Origin;
        }
        if (best == "風花雪月" && lines.Any(x => x.Contains("無双")))
            best = "無双 風花雪月";
        return (best, score);
    }

    private static (string Origin, double Score, float CenterX) CreateCandidate(
        IEnumerable<string> texts, RectangleF bounds, IReadOnlyCollection<string> expectedOrigins)
    {
        var (origin, score) = FindTitle(texts, expectedOrigins);
        return (origin, score, bounds.X + bounds.Width / 2);
    }

    private static List<string> ReadSubtitle(Bitmap image, RectangleF logo, int scale, Ocr ocr)
    {
        var region = RectangleF.FromLTRB(
            logo.Left + logo.Width * 0.35f,
            logo.Top + logo.Height * 0.6f,
            logo.Right + logo.Height * 0.6f,
            logo.Bottom + logo.Height * 0.9f);
        region.Intersect(new RectangleF(0, 0, image.Width, image.Height));
        if (region.Width < 1 || region.Height < 1)
            return [];

        // 文字が画像の端に接していると認識されにくいので余白を付ける
        const int padding = 40;
        using var enlarged = new Bitmap(
            (int)(region.Width * scale) + padding * 2,
            (int)(region.Height * scale) + padding * 2);
        using (var graphics = Graphics.FromImage(enlarged))
        {
            graphics.Clear(image.GetPixel((int)region.Right - 1, (int)region.Bottom - 1));
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(image,
                new RectangleF(padding, padding, region.Width * scale, region.Height * scale),
                region, GraphicsUnit.Pixel);
        }

        var path = Path.Combine(Path.GetTempPath(), $"feh-origin-{Guid.NewGuid():N}.png");
        try
        {
            enlarged.Save(path);
            return ocr.ConvertToText(path).Select(x => x.Text).ToList();
        }
        finally
        {
            File.Delete(path);
        }
    }

    // OCRは文字数をほぼ保って字形の似た別の字に化けるので、位置を揃えて一致する文字の割合を見る
    private static double GetSimilarity(string text, string title)
    {
        var best = 0;
        for (var offset = 1 - title.Length; offset < text.Length; offset++)
        {
            var matched = 0;
            for (var i = 0; i < title.Length; i++)
            {
                if (offset + i >= 0 && offset + i < text.Length && text[offset + i] == title[i])
                    matched++;
            }
            best = Math.Max(best, matched);
        }
        return (double)best / title.Length;
    }

    [GeneratedRegex("ファイ|フアイ|エム|Iム")]
    private static partial Regex LogoRegex();

    [GeneratedRegex(@"[^\p{L}\p{N}ー]")]
    private static partial Regex SymbolRegex();
}
