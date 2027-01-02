using System.Drawing;
using System.IO;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;

namespace FehVideoOcr;

/// <summary>アイコンの判定結果。Score は相関係数（最大1）。</summary>
public sealed record IconMatch(string Type, double Score);

/// <summary>
/// キャラクター名の右側に表示されるアイコンから、武器種と移動タイプを判定する。
/// </summary>
public sealed class HeroIconClassifier : IDisposable
{
    // 文字の高さがこのサイズになるように探索範囲を拡縮し、キャプチャ解像度の違いを吸収する。
    // 小さくすると、1ピクセル未満のずれで相関が下がり、色だけが違うアイコンを取り違えやすくなる
    private const double NormalizedNameHeight = 72;

    // 文字の高さに対するアイコン画像の高さの比。実測は約0.55だが、名前の長さや文字種で変わるため幅を持たせる
    private const double MinIconScale = 0.3;
    private const double MaxIconScale = 1.0;
    private const double IconScaleStep = 0.025;

    // シーズンアイコンは縁の色が英雄によって違い、右上に別のアイコンも重なるので、中央だけを比べる
    private const double MinSeasonIconScale = 0.45;
    private const double MaxSeasonIconScale = 1.1;
    private const double SeasonIconInnerRatio = 0.6;

    private static readonly Dictionary<string, string> s_moveTypes = new()
    {
        ["MoveType-Infantry"] = "歩行",
        ["MoveType-Armor"] = "重装",
        ["MoveType-Caverly"] = "騎馬",
        ["MoveType-Flier"] = "飛行",
    };

    private static readonly Dictionary<string, string> s_weaponTypes = new()
    {
        ["Red_Sword"] = "剣",
        ["Red_Tome"] = "赤魔",
        ["Red_Breath"] = "赤竜",
        ["Red_Beast"] = "赤獣",
        ["Red_Bow"] = "赤弓",
        ["Red_Dagger"] = "赤暗器",
        ["Blue_Lance"] = "槍",
        ["Blue_Tome"] = "青魔",
        ["Blue_Breath"] = "青竜",
        ["Blue_Beast"] = "青獣",
        ["Blue_Bow"] = "青弓",
        ["Blue_Dagger"] = "青暗器",
        ["Green_Axe"] = "斧",
        ["Green_Tome"] = "緑魔",
        ["Green_Breath"] = "緑竜",
        ["Green_Beast"] = "緑獣",
        ["Green_Bow"] = "緑弓",
        ["Green_Dagger"] = "緑暗器",
        // 無属性の弓・暗器・獣は、DB上では属性名が付かない
        ["Gray_Staff"] = "杖",
        ["Gray_Tome"] = "無魔",
        ["Gray_Breath"] = "無竜",
        ["Gray_Beast"] = "獣",
        ["Gray_Bow"] = "弓",
        ["Gray_Dagger"] = "暗器",
    };

    // 大地のシーズンは、DBでは「地」と書く
    private static readonly Dictionary<string, string> s_seasons = new()
    {
        ["Season_Fire_L"] = "火",
        ["Season_Water_L"] = "水",
        ["Season_Earth_L"] = "地",
        ["Season_Wind_L"] = "風",
        ["Season_Light_L"] = "光",
        ["Season_Dark_L"] = "闇",
        ["Season_Astra_L"] = "天",
        ["Season_Anima_L"] = "理",
    };

    private readonly List<IconTemplate> _weaponIcons = [];
    private readonly List<IconTemplate> _moveIcons = [];
    private readonly List<IconTemplate> _seasonIcons = [];

    public HeroIconClassifier()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Resources");
        try
        {
            LoadIcons(_weaponIcons, Path.Combine(directory, "WeaponTypeIcons"), s_weaponTypes);
            LoadIcons(_moveIcons, Path.Combine(directory, "MoveTypeIcons"), s_moveTypes);
            LoadIcons(_seasonIcons, Path.Combine(directory, "SeasonIcons"), s_seasons,
                MinSeasonIconScale, MaxSeasonIconScale, SeasonIconInnerRatio);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <param name="imagePath">キャプチャ画像</param>
    /// <param name="nameBounds">画像内のキャラクター名の範囲</param>
    public (IconMatch Weapon, IconMatch Move) Classify(string imagePath, RectangleF nameBounds)
    {
        var height = nameBounds.Height;
        using var region = LoadNormalizedRegion(imagePath, nameBounds, RectangleF.FromLTRB(
            // OCRがアイコンまで名前の一部として読むことがあるので、名前の末尾も含めて探す
            nameBounds.Right - height * 1.3f,
            nameBounds.Top - height * 0.6f,
            nameBounds.Right + height * 2f,
            nameBounds.Bottom + height * 0.8f));
        return region is null
            ? (new IconMatch("", 0), new IconMatch("", 0))
            : (FindBest(region, _weaponIcons), FindBest(region, _moveIcons));
    }

    /// <summary>画像の右上にある、伝承英雄・神階英雄のシーズンアイコンを探す。</summary>
    public IconMatch ClassifySeason(string imagePath, RectangleF nameBounds)
    {
        using var region = LoadNormalizedRegion(imagePath, nameBounds, RectangleF.FromLTRB(
            nameBounds.X + nameBounds.Width / 2, 0, float.MaxValue, nameBounds.Top * 0.35f));
        return region is null ? new IconMatch("", 0) : FindBest(region, _seasonIcons);
    }

    /// <summary>指定した範囲を切り出し、キャラクター名の高さが一定になるように拡大・縮小する。範囲が画像の外なら null を返す。</summary>
    private static Mat? LoadNormalizedRegion(string imagePath, RectangleF nameBounds, RectangleF area)
    {
        using var image = LoadImage(imagePath, ImreadModes.ColorBgr);
        area.Intersect(new RectangleF(PointF.Empty, image.Size));
        // 位置と幅を別々に丸めると、画像の外に1ピクセルはみ出すことがある
        var region = Rectangle.Intersect(Rectangle.Round(area), new Rectangle(Point.Empty, image.Size));
        if (region.Width <= 0 || region.Height <= 0)
            return null;

        using var cropped = new Mat(image, region);
        var normalized = new Mat();
        var scale = NormalizedNameHeight / nameBounds.Height;
        CvInvoke.Resize(cropped, normalized, Size.Empty, scale, scale, scale < 1 ? Inter.Area : Inter.Cubic);
        return normalized;
    }

    public void Dispose()
    {
        foreach (var icon in _weaponIcons.Concat(_moveIcons).Concat(_seasonIcons))
            icon.Dispose();
    }

    private static IconMatch FindBest(Mat region, List<IconTemplate> icons) =>
        icons.AsParallel().Select(icon => new IconMatch(icon.Type, GetMaxScore(region, icon))).MaxBy(x => x.Score)!;

    private static double GetMaxScore(Mat region, IconTemplate icon)
    {
        var best = 0.0;
        foreach (var (image, mask) in icon.Scaled)
        {
            if (image.Width > region.Width || image.Height > region.Height)
                continue;
            using var result = new Mat();
            CvInvoke.MatchTemplate(region, image, result, TemplateMatchingType.CcoeffNormed, mask);
            // 単色の領域では相関が NaN や無限大になるため、有効な値だけを見る
            foreach (var score in (float[,])result.GetData())
            {
                if (float.IsFinite(score) && score <= 1.001f && score > best)
                    best = score;
            }
        }
        return best;
    }

    private static void LoadIcons(List<IconTemplate> icons, string directory, Dictionary<string, string> types,
        double minScale = MinIconScale, double maxScale = MaxIconScale, double innerRatio = 1)
    {
        foreach (var (fileName, type) in types)
            icons.Add(new IconTemplate(type, Path.Combine(directory, fileName + ".png"), minScale, maxScale, innerRatio));
    }

    // CvInvoke.Imread は日本語を含むパスを開けないことがあるため、バイト列から読み込む
    private static Mat LoadImage(string path, ImreadModes mode)
    {
        var image = new Mat();
        CvInvoke.Imdecode(File.ReadAllBytes(path), mode, image);
        if (!image.IsEmpty)
            return image;
        image.Dispose();
        throw new InvalidDataException($"画像を読み込めませんでした: {path}");
    }

    private sealed class IconTemplate : IDisposable
    {
        public string Type { get; }
        public List<(Mat Image, Mat Mask)> Scaled { get; } = [];

        /// <param name="innerRatio">1未満の場合、この割合の半径の円の内側だけを照合に使う</param>
        public IconTemplate(string type, string path, double minScale, double maxScale, double innerRatio)
        {
            Type = type;
            using var source = LoadImage(path, ImreadModes.Unchanged);
            using var color = new Mat();
            using var alpha = new Mat();
            CvInvoke.CvtColor(source, color, ColorConversion.Bgra2Bgr);
            CvInvoke.ExtractChannel(source, alpha, 3);
            if (innerRatio < 1)
            {
                using var inner = new Mat(alpha.Size, DepthType.Cv8U, 1);
                inner.SetTo(new MCvScalar(0));
                CvInvoke.Circle(inner, new Point(alpha.Width / 2, alpha.Height / 2),
                    (int)(alpha.Width / 2 * innerRatio), new MCvScalar(255), -1);
                CvInvoke.BitwiseAnd(alpha, inner, alpha);
            }
            for (var ratio = minScale; ratio <= maxScale; ratio += IconScaleStep)
            {
                var scale = NormalizedNameHeight * ratio / source.Height;
                var image = new Mat();
                var mask = new Mat();
                CvInvoke.Resize(color, image, Size.Empty, scale, scale, Inter.Area);
                CvInvoke.Resize(alpha, mask, Size.Empty, scale, scale, Inter.Area);
                // 半透明の影は背景が混ざるので照合から除く
                CvInvoke.Threshold(mask, mask, 200, 255, ThresholdType.Binary);
                Scaled.Add((image, mask));
            }
        }

        public void Dispose()
        {
            foreach (var (image, mask) in Scaled)
            {
                image.Dispose();
                mask.Dispose();
            }
        }
    }
}
