using System.Drawing;
using FehVideoOcr;
using FehOcr.Common;
using Microsoft.Data.Sqlite;
using SnippingToolOcr;

namespace FehVideoOcrTest;

[TestClass]
public class HeroSkillTests
{
    private static readonly string s_resourceDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Resources"));

    private string _directory = "";
    private HeroReferenceData _data = null!;

    [TestInitialize]
    public void Initialize()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"feh-skill-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(_directory, HeroReferenceData.SkillsFileName)}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE skills (name TEXT, type TEXT);
                INSERT INTO skills VALUES
                    ('攻撃守備の凪4', 'パッシブB'), ('攻撃守備の絆4', 'パッシブA'), ('攻撃速さの凪4', 'パッシブB'),
                    ('月虹', '奥義'), ('竜裂', '奥義'), ('運命を変える!', '奥義'), ('氷蒼', '奥義'),
                    ('死からは逃れられぬ', 'パッシブC'), ('攻守の大共謀4', 'パッシブC'), ('攻速十紋章・見切り', 'パッシブC'),
                    ('獅子奮迅4', '聖印');
                """;
            command.ExecuteNonQuery();
        }
        _data = HeroReferenceData.Load(_directory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    /// <summary>紹介画像の後に表示される「習得可能スキル」の画像から、その英雄のスキルを読み取る。</summary>
    [TestMethod]
    public void ExtractHeroInfos_ReadsSkillsFromFollowingImages()
    {
        string[] paths = [.. new[]
        {
            "HeroSequence/06-hero.png", "HeroSequence/07-hero.png",
            "SkillDesc-04/Large-00.png", "SkillDesc-04/Large-01.png", "SkillDesc-04/Large-02.png",
            "HeroSequence/01-epithet.png", "HeroSequence/02-hero.png",
        }.Select(x => Path.Combine(s_resourceDirectory, x))];
        using var classifier = new HeroIconClassifier();

        var heroes = HeroInfoExtractor.ExtractHeroInfos(paths.Select(x => (ImageSource)x), classifier).Where(x => x.Hero != null).ToList();

        Assert.HasCount(2, heroes);
        CollectionAssert.AreEqual(paths[..5], heroes[0].ImageNames.ToArray());
        Assert.AreEqual("レア", heroes[0].Hero!.PureName);
        Assert.AreEqual("隠棲のブレス|宝杯の儀|攻守魔の竜尾|長距離ブレス|守魔信念・治癒", string.Join('|', heroes[0].Hero!.Skills));
        Assert.AreEqual("全力疾走の傭兵", heroes[1].Hero!.Epithet);
        Assert.IsEmpty(heroes[1].Hero!.Skills);
    }

    [TestMethod]
    [DataRow("垂B 攻撃守備の皿4", "パッシブB", "攻撃守備の凪4", "")]
    [DataRow("攻撃守備の凪4", "", "攻撃守備の凪4", "")]
    [DataRow("月虹@2", "", "月虹", "")]
    [DataRow("月虹 2", "", "月虹", "")]
    [DataRow("E竜裂", "", "竜裂", "")]
    [DataRow("多竜裂", "", "竜裂", "")]
    [DataRow("、死からは迷れられめ", "パッシブC", "死からは逃れられぬ", "みなしました")]
    [DataRow("攻速十紋章·見切り", "パッシブC", "攻速十紋章・見切り", "")]
    // 似ているが別のスキルなので、登録済みの名前に置き換えない
    [DataRow("攻速の大共謀4", "パッシブC", null, "確実ではありません")]
    [DataRow("攻守の大共謀5", "パッシブC", null, "確実ではありません")]
    [DataRow("真運命を変える!", "", null, "確実ではありません")]
    [DataRow("氷華", "", null, "確実ではありません")]
    [DataRow("獅子奮迅4", "パッシブA", null, "確実ではありません")]
    public void Decide_CorrectsOnlyMisreadings(string text, string type, string? expected, string expectedNote)
    {
        var readings = new[] { HeroSkillReader.GetNameCandidates(text, type, type == "") };
        var skill = HeroSkillReader.Decide(readings, type, _data);
        Assert.AreEqual(expected != null, skill.IsKnown);
        if (expected != null)
            Assert.AreEqual(expected, skill.Name);
        if (expected != null && expectedNote == "")
            Assert.AreEqual("", skill.Note);
        else
            Assert.Contains(expectedNote, skill.Note);
    }

    [TestMethod]
    public void ReadNameLines_UsesLargeTextAndDetectsTypes()
    {
        var lines = new[]
        {
            CreateLine("習得可能スキル(★5時)", 240, 40, 62),
            CreateLine("紋章の剣", 190, 200, 65), CreateLine("威力:16", 120, 280, 31), CreateLine("射程:1", 290, 280, 31), CreateLine("説明", 120, 330, 31),
            CreateLine("引き戻し", 190, 400, 65), CreateLine("射程:1", 120, 480, 31), CreateLine("説明", 120, 520, 31),
            CreateLine("C重装の双氷", 115, 600, 72), CreateLine("35", 585, 620, 60), CreateLine("説明", 120, 690, 31),
            CreateLine("PA 攻守魔の竜尾", 129, 760, 69), CreateLine("説明", 120, 840, 31),
            CreateLine("紋章士効果", 129, 900, 69), CreateLine("説明", 120, 980, 31), CreateLine("説明", 120, 1020, 31),
        };
        CollectionAssert.AreEqual(
            new[] { "紋章の剣:武器", "引き戻し:サポート", "C重装の双氷:", "PA 攻守魔の竜尾:パッシブA" },
            HeroSkillReader.ReadNameLines(lines).Select(x => $"{x.Text}:{x.Type}").ToArray());
    }

    /// <summary>登録済みの名前と似ていても、何度読んでも同じなら新しいスキルとする。</summary>
    [TestMethod]
    [DataRow("真運命を変える!|真運命を変える!|運命を変える!|真運命を変える!", "", "真運命を変える!", false, "")]
    [DataRow("竜裂・神|竜裂・神", "", "竜裂・神", false, "")]
    [DataRow("攻撃守備の絣4|攻撃守備の絣4|攻撃守備の絣4", "パッシブA", "攻撃守備の絣4", false, "よく似ています")]
    [DataRow("攻撃守備の絣4|攻撃守備の絣4|攻撃守備の継4", "パッシブA", "攻撃守備の絆4", true, "みなしました")]
    [DataRow("巴水蒼|巴水蒼|氷蒼", "", "氷蒼", true, "")]
    public void Decide_DistinguishesNewSkillsFromMisreadings(
        string texts, string type, string expected, bool expectedKnown, string expectedNote)
    {
        var readings = texts.Split('|').Select(x => HeroSkillReader.GetNameCandidates(x, type, type == "")).ToList();
        var skill = HeroSkillReader.Decide(readings, type, _data);
        Assert.AreEqual(expected, skill.Name);
        Assert.AreEqual(expectedKnown, skill.IsKnown);
        if (expectedNote == "")
            Assert.AreEqual("", skill.Note);
        else
            Assert.Contains(expectedNote, skill.Note);
    }

    [TestMethod]
    [DataRow("攻守鼓譟·強化無効", "攻守鼓譟・強化無効")]
    [DataRow("春兎の卵＋", "春兎の卵+")]
    [DataRow("お疲れ様です！", "お疲れ様です!")]
    [DataRow("初擊･鼓動", "初撃・鼓動")]
    [DataRow("羽ばたけ,私!", "羽ばたけ、私!")]
    [DataRow("真あの世行きよ…", "真あの世行きよ…")]
    public void SkillName_UnifiesSymbols(string name, string expected) => Assert.AreEqual(expected, SkillName.Normalize(name));

    /// <summary>スキルDBに新しいスキルがない状態から、英雄とスキルを同じ名前で両方のDBに登録する。</summary>
    [TestMethod]
    public void Register_AddsHeroAndNewSkillsToBothDatabases()
    {
        var heroDb = Path.Combine(_directory, "feh-heroes.sqlite3");
        File.Copy(Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3"), heroDb);
        Execute(SkillDb, """
            DROP TABLE skills;
            CREATE TABLE skills (id INTEGER PRIMARY KEY, name TEXT, description TEXT, type TEXT, count INTEGER, might INTEGER);
            INSERT INTO skills (name, description, type) VALUES ('攻守魔の竜尾', '登録済みの説明', 'パッシブA');
            """);
        string[] sources = ["HeroSequence/05-epithet.png", "HeroSequence/06-hero.png", "SkillDesc-04/Large-00.png", "SkillDesc-04/Large-01.png", "SkillDesc-04/Large-02.png"];
        // 動画から取り出した画像と同じく、ファイルのないメモリ上の画像を使う
        var images = sources.Select((x, i) => new ImageSource($"register-{i}.png", File.ReadAllBytes(Path.Combine(s_resourceDirectory, x)))).ToList();

        var result = HeroSkillRegistrar.Register(images, heroDb, SkillDb, _ => { });

        Assert.AreEqual(1, result.AddedHeroCount);
        Assert.AreEqual(4, result.AddedSkillCount);
        var skills = Query(heroDb, "SELECT skills FROM heroes ORDER BY id DESC LIMIT 1").Single();
        Assert.AreEqual("|隠棲のブレス|宝杯の儀|攻守魔の竜尾|長距離ブレス|守魔信念・治癒|", skills);
        CollectionAssert.AreEqual(
            new[] { "攻守魔の竜尾:パッシブA::", "隠棲のブレス:武器::16", "宝杯の儀:奥義:5:", "長距離ブレス:パッシブB::", "守魔信念・治癒:パッシブC::" },
            Query(SkillDb, "SELECT name || ':' || type || ':' || coalesce(count, '') || ':' || coalesce(might, '') FROM skills ORDER BY id").ToArray());
        Assert.AreEqual("登録済みの説明", Query(SkillDb, "SELECT description FROM skills WHERE name = '攻守魔の竜尾'").Single());
        Assert.IsEmpty(Query(SkillDb, "SELECT name FROM skills WHERE length(description) < 5"));
        // 確認してほしい点はメッセージだけで知らせ、DBには書き込まない
        Assert.IsNotEmpty(result.Messages);
        Assert.IsEmpty(Query(SkillDb, "SELECT name FROM skills WHERE name || description LIKE '%※%'"));

        // もう一度実行しても増えない
        var again = HeroSkillRegistrar.Register(images, heroDb, SkillDb, _ => { });
        Assert.AreEqual((0, 0, 0), (again.AddedHeroCount, again.AddedSkillCount, again.FilledHeroCount));
    }

    private string SkillDb => Path.Combine(_directory, HeroReferenceData.SkillsFileName);

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static List<string> Query(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
            values.Add(reader.GetString(0));
        return values;
    }

    [TestMethod]
    public void Merge_OrdersByTypeAndRemovesDuplicates()
    {
        var merged = HeroSkillReader.Merge(
        [
            new("攻撃守備の凧4", "パッシブB", false), new("紋章の剣", "武器", false), new("攻撃守備の凪4", "パッシブB", true),
            new("竜裂", "奥義", true), new("竜裂", "奥義", true), new("引き戻し", "サポート", true),
        ]);
        Assert.AreEqual("紋章の剣|引き戻し|竜裂|攻撃守備の凪4", string.Join('|', merged.Select(x => x.Name)));
    }

    /// <summary>「初撃」と「追撃」は読み間違いではないので、登録済みの名前に直さない。</summary>
    [TestMethod]
    public void Decide_DoesNotCorrectFirstStrikeToFollowUp()
    {
        _data.AddSkill("霹靂閃電・初撃鼓動", "パッシブC");
        var skill = HeroSkillReader.Decide([["霹靂閃電・追撃鼓動"], ["霹靂閃電・追撃鼓動"], ["露靂閃電・追撃鼓動"]], "パッシブC", _data);
        Assert.AreEqual(("霹靂閃電・追撃鼓動", false), (skill.Name, skill.IsKnown));
    }

    [TestMethod]
    public void Decide_PrefersReadingWithKnownParts()
    {
        _data.AddSkill("霹靂閃電・初撃鼓動", "パッシブC");
        _data.AddSkill("迅雷風烈・追撃鼓動", "パッシブC");
        string[] readings = ["譯屋閃電・追撃鼓動", "幸歷閃電・追撃鼓動", "驛靂閃電・追撃鼓動", "霹靂閃電・追撃鼓動"];
        Assert.AreEqual("霹靂閃電・追撃鼓動", HeroSkillReader.Decide([.. readings.Select(x => new[] { x })], "パッシブC", _data).Name);
    }

    /// <summary>同じスキルが2枚の画像に写っている場合は、両方の読み取り結果を合わせて1つの名前に決める。</summary>
    [TestMethod]
    public void Merge_DecidesNameFromReadingsOfAllImages()
    {
        var merged = HeroSkillReader.Merge(
        [
            Create("露屋閃電・追撃鼓動", "霹靂閃電・追撃鼓動", "霹靂閃電・追撃鼓動"),
            Create("譯歷閃雷・追撃鼓動", "幸歷閃電・追撃鼓動", "霹靂閃電・追撃鼓動"),
        ], _data);
        Assert.AreEqual("霹靂閃電・追撃鼓動", string.Join('|', merged.Select(x => x.Name)));

        static HeroSkill Create(params string[] readings) =>
            new(readings[0], "パッシブC", false) { Readings = [.. readings.Select(x => new[] { x })] };
    }

    [TestMethod]
    public void Database_StoresSkillsAndFillsOnlyEmptyOnes()
    {
        var path = Path.Combine(_directory, "heroes.sqlite3");
        File.Copy(Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3"), path);
        var hero = new HeroInfo("テスト英雄", ["絵師"], ["声優"], "剣", "歩行") { Epithet = "二つ名", Skills = ["紋章の剣", "竜裂"] };

        Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(hero, path));
        Assert.AreEqual("|紋章の剣|竜裂|", HeroInfoExtractor.FindRegisteredHero(hero, path).Registered!.Skills);

        // 登録済みの値は上書きしない
        var changed = hero with { Skills = ["紋章の剣", "月虹"] };
        Assert.IsFalse(HeroInfoExtractor.FillSkillsInSqlite3Db(changed, path));
        var registered = HeroInfoExtractor.FindRegisteredHero(changed, path).Registered!;
        Assert.AreEqual("|紋章の剣|竜裂|", registered.Skills);
        CollectionAssert.AreEqual(new[] { "月虹" }, HeroInfoExtractor.GetUnregisteredSkills(changed, registered).ToArray());

        var empty = hero with { PureName = "空の英雄", Skills = [] };
        Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(empty, path));
        Assert.IsFalse(HeroInfoExtractor.FillSkillsInSqlite3Db(empty, path));
        Assert.IsTrue(HeroInfoExtractor.FillSkillsInSqlite3Db(empty with { Skills = ["竜裂"] }, path));
        Assert.AreEqual("|竜裂|", HeroInfoExtractor.FindRegisteredHero(empty, path).Registered!.Skills);
    }

    private static Line CreateLine(string text, float x, float y, float height)
    {
        var right = x + text.Length * height;
        return new Line { Text = text, X1 = x, Y1 = y, X2 = right, Y2 = y, X3 = right, Y3 = y + height, X4 = x, Y4 = y + height };
    }
}
