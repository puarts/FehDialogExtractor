using System.Drawing;
using FehVideoOcr;
using FehOcr.Common;
using SnippingToolOcr;

namespace FehVideoOcrTest;

[TestClass]
public class HeroEpithetTests
{
    [TestMethod]
    public void ExtractHeroInfos_ReadsEpithetsFromPrecedingImages()
    {
        var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Resources/HeroSequence"));
        using var classifier = new HeroIconClassifier();
        var heroes = HeroInfoExtractor.ExtractHeroInfos(Directory.GetFiles(directory).Order(StringComparer.Ordinal).Select(x => (ImageSource)x), classifier)
            .Where(x => x.Hero != null)
            .Select(x => $"{string.Join("+", x.ImageNames.Select(Path.GetFileName))} {x.Hero!.Epithet} {x.Hero.WeaponType} {x.Hero.MoveType} {(x.Hero.Season == "" ? "" : x.Hero.Name)} {x.Hero.Season}".TrimEnd())
            .ToArray();

        CollectionAssert.AreEqual(new[]
        {
            "02-hero.png 全力疾走の傭兵 剣 歩行",
            "04-hero.png ぴかぴか妹王女 斧 歩行", // 2行に分かれている
            "06-hero.png+07-hero.png 最後の眷属 青竜 歩行 伝承レア 風",
        }, heroes);
    }

    [TestMethod]
    [DataRow("最後の眷属", 0.66f, -7f, true)]
    [DataRow("可能性の器", 0.67f, -4.6f, true)]
    [DataRow("外伝ストーリー", 0.39f, -8.8f, false)]
    [DataRow("忍び寄る死と冬", 0.52f, -9.5f, false)]
    [DataRow("アイク", 0.66f, 0f, false)]
    [DataRow("430", 0.66f, -7f, false)]
    public void IsEpithetLine_UsesPositionAndAngle(string text, float centerY, float angle, bool expected)
    {
        const float width = 600, height = 90;
        var dy = MathF.Tan(angle * MathF.PI / 180) * width;
        var top = centerY * 1000 - (height + dy) / 2;
        var line = new Line
        {
            Text = text,
            X1 = 100, Y1 = top, X2 = 100 + width, Y2 = top + dy,
            X3 = 100 + width, Y3 = top + dy + height, X4 = 100, Y4 = top + height,
        };
        Assert.AreEqual(expected, HeroEpithetReader.IsEpithetLine(line, new Size(800, 1000)));
    }

    [TestMethod]
    public void Tracker_LinksEpithetToFollowingHeroOnly()
    {
        var tracker = new HeroEpithetTracker();
        Assert.AreEqual("", tracker.GetEpithet("マルス"));

        // 複数の画像から多数決で決め、切り替わり途中の画像を挟んでも結び付ける
        tracker.AddOtherImage(["誤読", "二つ名A"]);
        tracker.AddOtherImage(["二つ名A"]);
        tracker.AddOtherImage([]);
        Assert.AreEqual("二つ名A", tracker.GetEpithet("シーダ"));
        tracker.AddOtherImage([]);
        Assert.AreEqual("二つ名A", tracker.GetEpithet("シーダ"));
        // 次の英雄に前の英雄の二つ名を付けない
        Assert.AreEqual("", tracker.GetEpithet("クロム"));

        tracker.AddOtherImage(["二つ名B"]);
        Assert.AreEqual("二つ名B", tracker.GetEpithet("クロム"));
        tracker.AddOtherImage(["二つ名C"]);
        Assert.AreEqual("二つ名C", tracker.GetEpithet("クロム"));

        // 離れすぎた二つ名は使わない
        tracker.AddOtherImage(["二つ名D"]);
        for (var i = 0; i < 3; i++)
            tracker.AddOtherImage([]);
        Assert.AreEqual("", tracker.GetEpithet("ルフレ"));
    }
}
