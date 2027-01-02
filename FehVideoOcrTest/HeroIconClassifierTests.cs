using System.Drawing;
using System.Drawing.Drawing2D;
using FehVideoOcr;

namespace FehVideoOcrTest;

[TestClass]
public class HeroIconClassifierTests
{
    /// <summary>紹介画像（1080x1920）の右上 320x260 だけを切り出した画像で、8種類のシーズンを見分けられることを確認する。</summary>
    [TestMethod]
    [DataRow("Fire", 1219f, 149f, "火")]
    [DataRow("Water", 1213f, 174f, "水")]
    [DataRow("Earth", 1233f, 135f, "地")]
    [DataRow("Wind", 1225f, 162f, "風")]
    [DataRow("Light", 1213f, 173f, "光")]
    [DataRow("Dark", 1234f, 131f, "闇")]
    [DataRow("Astra", 1200f, 191f, "天")]
    [DataRow("Anima", 1213f, 157f, "理")]
    public void ClassifySeason_RecognizesRealIcons(string fileName, float nameTop, float nameHeight, string expected)
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Resources/SeasonImages", fileName + ".png"));
        using var classifier = new HeroIconClassifier();
        var result = classifier.ClassifySeason(path, new RectangleF(-400, nameTop, 400, nameHeight));
        Assert.AreEqual(expected, result.Type);
        Assert.IsGreaterThan(0.9, result.Score);
    }

    /// <summary>名前の位置に端数があっても、画像の外を切り出そうとして失敗しないことを確認する。</summary>
    [TestMethod]
    public void ClassifySeason_AcceptsFractionalBounds()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Resources/SeasonImages/Fire.png"));
        using var classifier = new HeroIconClassifier();
        for (var offset = 0f; offset < 2; offset += 0.25f)
            classifier.ClassifySeason(path, new RectangleF(99.5f + offset, 1219, 100, 149));
    }

    /// <summary>
    /// 実際のキャプチャ画像のアイコンを差し替え、全種類のアイコンを取り違えないことを確認する。
    /// </summary>
    [TestMethod]
    [DataRow(1.0f)]
    [DataRow(0.75f)]
    public void Classify_DistinguishesAllIcons(float captureScale)
    {
        var resources = Path.Combine(AppContext.BaseDirectory, "Resources");
        var weapons = Directory.GetFiles(Path.Combine(resources, "WeaponTypeIcons"), "*.png");
        var moves = Directory.GetFiles(Path.Combine(resources, "MoveTypeIcons"), "*.png");
        Assert.HasCount(24, weapons);
        Assert.HasCount(4, moves);

        var capturePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "../../../Resources/HeroImages/capture-20260808-0838-51-320.png"));
        // 「クロム」の文字の範囲
        var nameBounds = new RectangleF(140 * captureScale, 644 * captureScale, 233 * captureScale, 72 * captureScale);
        var path = Path.Combine(Path.GetTempPath(), $"feh-icon-test-{Guid.NewGuid():N}.png");
        using var classifier = new HeroIconClassifier();
        try
        {
            for (var i = 0; i < weapons.Length; i++)
            {
                var weapon = weapons[i];
                var move = moves[i % moves.Length];
                SaveComposite(capturePath, weapon, move, captureScale, path);

                var result = classifier.Classify(path, nameBounds);

                Console.WriteLine($"{Path.GetFileName(weapon)}, {Path.GetFileName(move)}: {result}");
                Assert.AreEqual(GetWeaponType(weapon), result.Weapon.Type, weapon);
                Assert.AreEqual(GetMoveType(move), result.Move.Type, move);
                Assert.IsGreaterThan(0.8, result.Weapon.Score, weapon);
                Assert.IsGreaterThan(0.8, result.Move.Score, move);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void SaveComposite(string capturePath, string weaponPath, string movePath, float scale, string outputPath)
    {
        using var capture = new Bitmap(capturePath);
        using var source = new Bitmap(capture);
        using var weapon = new Bitmap(weaponPath);
        using var move = new Bitmap(movePath);
        using (var graphics = Graphics.FromImage(capture))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            // 元のアイコンを右隣の背景で消してから重ねる
            graphics.DrawImage(source, new Rectangle(390, 630, 50, 100), new Rectangle(440, 630, 50, 100), GraphicsUnit.Pixel);
            graphics.DrawImage(weapon, new Rectangle(395, 636, 39, 40));
            graphics.DrawImage(move, new Rectangle(396, 685, 36, 36));
        }
        using var resized = new Bitmap(capture, (int)(capture.Width * scale), (int)(capture.Height * scale));
        resized.Save(outputPath);
    }

    private static string GetWeaponType(string path)
    {
        var parts = Path.GetFileNameWithoutExtension(path).Split('_');
        var color = parts[0] switch { "Red" => "赤", "Blue" => "青", "Green" => "緑", _ => "" };
        return parts[1] switch
        {
            "Sword" => "剣",
            "Lance" => "槍",
            "Axe" => "斧",
            "Staff" => "杖",
            "Tome" => (color == "" ? "無" : color) + "魔",
            "Breath" => (color == "" ? "無" : color) + "竜",
            "Beast" => color + "獣",
            "Bow" => color + "弓",
            "Dagger" => color + "暗器",
            _ => throw new ArgumentException(path),
        };
    }

    private static string GetMoveType(string path) => Path.GetFileNameWithoutExtension(path) switch
    {
        "MoveType-Infantry" => "歩行",
        "MoveType-Armor" => "重装",
        "MoveType-Caverly" => "騎馬",
        "MoveType-Flier" => "飛行",
        _ => throw new ArgumentException(path),
    };
}
