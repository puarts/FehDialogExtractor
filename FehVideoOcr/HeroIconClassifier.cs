using System.Drawing;
using System.IO;
using Emgu.CV;
using Emgu.CV.CvEnum;

namespace FehVideoOcr;

/// <summary>アイコンの判定結果。Score は相関係数（最大1）。</summary>
public sealed record IconMatch(string Type, double Score);

/// <summary>
/// キャラクター名の右側に表示されるアイコンから、武器種と移動タイプを判定する。
/// </summary>
public sealed class HeroIconClassifier : IDisposable
{
    // 文字の高さがこのサイズになるように探索範囲を拡縮し、キャプチャ解像度の違いを吸収する
    private const double NormalizedNameHeight = 48;

    // 文字の高さに対するアイコン画像の高さの比。実測は約0.55だが、名前の長さや文字種で変わるため幅を持たせる
    private const double MinIconScale = 0.3;
    private const double MaxIconScale = 1.0;
    private const double IconScaleStep = 0.025;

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

    private readonly List<IconTemplate> _weaponIcons = [];
    private readonly List<IconTemplate> _moveIcons = [];

    public HeroIconClassifier()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Resources");
        try
        {
            LoadIcons(_weaponIcons, Path.Combine(directory, "WeaponTypeIcons"), s_weaponTypes);
            LoadIcons(_moveIcons, Path.Combine(directory, "MoveTypeIcons"), s_moveTypes);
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
        using var image = LoadImage(imagePath, ImreadModes.ColorBgr);
        var height = nameBounds.Height;
        var region = Rectangle.Round(RectangleF.FromLTRB(
            // OCRがアイコンまで名前の一部として読むことがあるので、名前の末尾も含めて探す
            nameBounds.Right - height * 1.3f,
            nameBounds.Top - height * 0.6f,
            nameBounds.Right + height * 2f,
            nameBounds.Bottom + height * 0.8f));
        region.Intersect(new Rectangle(Point.Empty, image.Size));
        if (region.Width <= 0 || region.Height <= 0)
            return (new IconMatch("", 0), new IconMatch("", 0));

        using var cropped = new Mat(image, region);
        using var normalized = new Mat();
        var scale = NormalizedNameHeight / height;
        CvInvoke.Resize(cropped, normalized, Size.Empty, scale, scale, scale < 1 ? Inter.Area : Inter.Cubic);
        return (FindBest(normalized, _weaponIcons), FindBest(normalized, _moveIcons));
    }

    public void Dispose()
    {
        foreach (var icon in _weaponIcons.Concat(_moveIcons))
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

    private static void LoadIcons(List<IconTemplate> icons, string directory, Dictionary<string, string> types)
    {
        foreach (var (fileName, type) in types)
            icons.Add(new IconTemplate(type, Path.Combine(directory, fileName + ".png")));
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

        public IconTemplate(string type, string path)
        {
            Type = type;
            using var source = LoadImage(path, ImreadModes.Unchanged);
            using var color = new Mat();
            using var alpha = new Mat();
            CvInvoke.CvtColor(source, color, ColorConversion.Bgra2Bgr);
            CvInvoke.ExtractChannel(source, alpha, 3);
            for (var ratio = MinIconScale; ratio <= MaxIconScale; ratio += IconScaleStep)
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
