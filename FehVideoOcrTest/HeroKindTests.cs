using System.Drawing;
using FehVideoOcr;
using FehOcr.Common;
using SnippingToolOcr;

namespace FehVideoOcrTest;

[TestClass]
public class HeroKindTests
{
    private static readonly string s_resourceDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Resources"));

    [TestMethod]
    public void ExtractHeroInfos_ReadsKindsFromPrecedingImages()
    {
        using var classifier = new HeroIconClassifier();
        var heroes = HeroInfoExtractor.ExtractHeroInfos(
                Directory.GetFiles(Path.Combine(s_resourceDirectory, "HeroKindSequence")).Order(StringComparer.Ordinal).Select(x => (ImageSource)x), classifier)
            .Where(x => x.Hero != null)
            .Select(x => $"{x.Hero!.Name} {x.Hero.Epithet} {x.Hero.SpecialType} {x.Hero.HowToGet}")
            .ToArray();

        CollectionAssert.AreEqual(new[]
        {
            // シーズンアイコンは救世英雄のアイコンに一部が隠れている
            "救世リーヴ 篡奪の死の王 救世地 救世英雄",
            // 超英雄は動画の最初だけに表示され、後の英雄にも当てはまる
            "ルフレ 秘湯の名軍師 魔器 超英雄",
            // 双界英雄は、紹介画像の後の「双界スキル」で分かる
            "マルス 時を越えた湯治 双界 超英雄",
        }, heroes);
    }

    [TestMethod]
    [DataRow("魔器英雄", "魔器")]
    [DataRow("お供英雄 参戦!", "お供")]
    [DataRow("つながり英雄", "つながり")]
    [DataRow("紋章上英雄", "紋章士")] // 実際の読み間違い
    [DataRow("超英雄", "超")]
    [DataRow("新英雄", "新")]
    [DataRow("大英雄", "")]
    [DataRow("伝説英雄", "伝承")]
    [DataRow("11人の英雄たちが", "")]
    [DataRow("紋章士英雄は", "")]
    [DataRow("参戦!", "")]
    public void Parse_RecognizesKinds(string text, string expected) => Assert.AreEqual(expected, HeroKindReader.Parse(text));

    [TestMethod]
    [DataRow(430f, 110f, "魔器")]
    [DataRow(560f, 36f, "")] // 最後の画面の「超英雄登場!」などの小さな文字
    [DataRow(900f, 110f, "")]
    public void Read_UsesPositionAndSize(float y, float height, string expected) =>
        Assert.AreEqual(expected, HeroKindReader.Read([CreateLine("魔器英雄", 60, y, 440, height)], new Size(562, 1000)));

    [TestMethod]
    [DataRow("比翼スキル", "比翼")]
    [DataRow("山 双界スキル", "双界")]
    [DataRow("自分が双界スキルを使用済みなら、再使用可能にする", "")]
    [DataRow("習得可能スキル(★5時)", "")]
    public void ReadDuoSkill_RecognizesOnlyTitle(string text, string expected) =>
        Assert.AreEqual(expected, HeroKindReader.ReadDuoSkill([CreateLine(text, 100, 400, 200, 35)]));

    [TestMethod]
    [DataRow("魔器", false, "", "魔器○○", "魔器", "魔器英雄")]
    [DataRow("魔器", true, "", "○○", "魔器", "超英雄")]
    [DataRow("響心", false, "", "響心○○", "響心", "響心英雄")]
    [DataRow("お供", false, "", "お供○○", "お供", "お供英雄")]
    [DataRow("つながり", false, "", "つながり○○", "つながり", "つながり英雄")]
    [DataRow("紋章士", false, "", "紋章士○○", "紋章士", "紋章士英雄")]
    [DataRow("開花", false, "", "開花○○", "開花", "ガチャ")]
    [DataRow("双界", false, "", "双界○○", "双界", "ガチャ")]
    [DataRow("比翼", true, "", "○○", "比翼", "超英雄")]
    [DataRow("救世", false, "火", "救世○○", "救世火", "救世英雄")]
    [DataRow("伝承", false, "", "伝承○○", "", "伝承英雄ガチャ")]
    [DataRow("", false, "光", "神階○○", "神階光", "神階英雄ガチャ")]
    [DataRow("", true, "", "○○", "", "超英雄")]
    [DataRow("", false, "", "○○", "", "")]
    public void HeroInfo_ConvertsKindToDatabaseValues(
        string kind, bool isSeasonalHero, string season, string name, string specialType, string howToGet)
    {
        var hero = new HeroInfo("○○", ["絵師"], ["声優"]) { DisplayedKind = kind, IsSeasonalHero = isSeasonalHero, Season = season };
        Assert.AreEqual((name, specialType, howToGet), (hero.Name, hero.SpecialType, hero.HowToGet));
    }

    /// <summary>「新英雄 参戦!」と表示された動画では、特殊な種類のない英雄の入手方法だけが「ガチャ」になる。</summary>
    [TestMethod]
    [DataRow("", "ガチャ")]
    [DataRow("魔器", "魔器英雄")]
    public void HeroInfo_UsesGachaForNewHeroes(string kind, string howToGet) =>
        Assert.AreEqual(howToGet, (new HeroInfo("○○", ["絵師"], ["声優"]) { DisplayedKind = kind, IsNewHero = true }).HowToGet);

    /// <summary>種類が表示された後の最初の英雄でも、「双界スキル」を読み取る。</summary>
    [TestMethod]
    public void ExtractHeroInfos_ReadsDuoSkillOfFirstHero()
    {
        string[] names = ["04-kind-seasonal.png", "08-epithet.png", "09-hero.png", "10-duo-skill.png"];
        using var classifier = new HeroIconClassifier();
        var hero = HeroInfoExtractor.ExtractHeroInfos(names.Select(x => (ImageSource)Path.Combine(s_resourceDirectory, "HeroKindSequence", x)), classifier)
            .Single(x => x.Hero != null).Hero!;
        Assert.AreEqual(("双界", "超英雄"), (hero.SpecialType, hero.HowToGet));
    }

    [TestMethod]
    public void Tracker_LinksKindToFollowingHeroOnly()
    {
        var tracker = new HeroEpithetTracker();
        tracker.AddKindImage("魔器");
        tracker.AddKindImage("魔器");
        tracker.AddOtherImage([]);
        tracker.AddOtherImage([]);
        tracker.AddOtherImage([]);
        tracker.AddOtherImage(["二つ名A"]);
        Assert.AreEqual("魔器", tracker.GetKind("マルス"));
        Assert.AreEqual("二つ名A", tracker.GetEpithet("マルス"));
        Assert.AreEqual("魔器", tracker.GetKind("マルス"));

        // 次の英雄に前の英雄の種類を付けない
        tracker.AddOtherImage(["二つ名B"]);
        Assert.AreEqual("", tracker.GetKind("シーダ"));

        // 紹介画像がないまま離れた種類は使わない
        tracker.AddKindImage("お供");
        for (var i = 0; i < 5; i++)
            tracker.AddOtherImage([]);
        Assert.AreEqual("", tracker.GetKind("クロム"));

        // 超英雄は、ほかの種類が表示されても続く
        tracker.AddKindImage("超");
        tracker.AddKindImage("魔器");
        Assert.AreEqual("魔器", tracker.GetKind("ルフレ"));
        Assert.IsTrue(tracker.IsSeasonalHero);
        tracker.AddKindImage("新");
        Assert.IsFalse(tracker.IsSeasonalHero);
        Assert.IsTrue(tracker.IsNewHero);
    }

    [TestMethod]
    public void Database_StoresKindAndFillsOnlyEmptyColumns()
    {
        var path = Path.Combine(Path.GetTempPath(), $"feh-kind-{Guid.NewGuid():N}.sqlite3");
        try
        {
            File.Copy(Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3"), path);
            var hero = new HeroInfo("テスト英雄", ["絵師"], ["声優"], "剣", "歩行") { Epithet = "二つ名" };
            Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(hero, path));
            Assert.AreEqual(("", ""), GetKind(hero));
            Assert.IsEmpty(HeroInfoExtractor.FillKindInSqlite3Db(hero, path));

            var arcane = hero with { DisplayedKind = "魔器" };
            CollectionAssert.AreEqual(new[] { "special_type", "how_to_get" }, HeroInfoExtractor.FillKindInSqlite3Db(arcane, path).ToArray());
            Assert.AreEqual(("|魔器|", "魔器英雄"), GetKind(hero));
            // 登録済みの値は上書きしない
            Assert.IsEmpty(HeroInfoExtractor.FillKindInSqlite3Db(hero with { DisplayedKind = "響心" }, path));
            Assert.AreEqual(("|魔器|", "魔器英雄"), GetKind(hero));

            var emblem = hero with { PureName = "別の英雄", DisplayedKind = "紋章士" };
            Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(emblem, path));
            Assert.AreEqual("紋章士別の英雄", HeroInfoExtractor.FindRegisteredHero(emblem, path).Registered!.Name);
            Assert.AreEqual(("|紋章士|", "紋章士英雄"), GetKind(emblem));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }

        (string, string) GetKind(HeroInfo x) =>
            HeroInfoExtractor.FindRegisteredHero(x, path).Registered is { } registered ? (registered.SpecialType, registered.HowToGet) : ("なし", "なし");
    }

    /// <summary>2行の二つ名の1行しか読めなくても、登録済みの英雄を重複して登録しない。</summary>
    [TestMethod]
    [DataRow("決意の王女", "azuタロウ", "響心エイリーク")]
    [DataRow("決意の王女", "別の絵師", null)]
    public void FindRegisteredHero_AcceptsPartOfEpithet(string epithet, string illustrator, string? expected) =>
        Assert.AreEqual(expected, HeroInfoExtractor.FindRegisteredHero(
            new HeroInfo("エイリーク", [illustrator], ["x"], "斧", "歩行") { Epithet = epithet },
            Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3")).Registered?.Name);

    private static Line CreateLine(string text, float x, float y, float width, float height) => new()
    {
        Text = text, X1 = x, Y1 = y, X2 = x + width, Y2 = y, X3 = x + width, Y3 = y + height, X4 = x, Y4 = y + height,
    };
}
