using FehVideoOcr;
using FehOcr.Common;
using Microsoft.Data.Sqlite;
using SnippingToolOcr;

namespace FehVideoOcrTest;

[TestClass]
public class HeroInfoExtractorTests
{
    private static readonly string s_resourceDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Resources"));

    private static readonly (string Image, string DbName)[] s_heroes =
    [
        ("capture-20260808-0838-51-320.png", "浴衣クロム"),
        ("capture-20260808-0842-16-531.png", "浴衣マルス"),
        ("capture-20260808-0906-56-384.png", "浴衣シーダ"),
        ("capture-20260808-0949-36-899.png", "浴衣ルフレ"),
    ];

    [TestMethod]
    [DataRow("capture-20260808-0838-51-320.png", "クロム", "kuren", "杉田智和", "槍", "騎馬", "青", "覚醒")]
    [DataRow("capture-20260808-0842-16-531.png", "マルス", "麻谷知世", "緑川光|小林ゆう", "剣", "歩行", "赤", "紋章の謎|覚醒")]
    [DataRow("capture-20260808-0906-56-384.png", "シーダ", "いちかわはる", "早見沙織", "緑魔", "飛行", "緑", "紋章の謎")]
    // このロゴは「覚醒」がつぶれていて読めないため、出典は空になる
    [DataRow("capture-20260808-0949-36-899.png", "ルフレ", "あいを", "沢城みゆき", "無魔", "飛行", "無", "")]
    public void ExtractHeroInfo_ReadsTextAndIcons(
        string image, string pureName, string illustrators, string cvs, string weaponType, string moveType,
        string color, string origins)
    {
        using var classifier = new HeroIconClassifier();
        var hero = HeroInfoExtractor.ExtractHeroInfo(GetImagePath(image), classifier);

        Assert.IsNotNull(hero);
        Assert.AreEqual(pureName, hero.PureName);
        Assert.AreEqual(illustrators, string.Join('|', hero.Illustrators));
        Assert.AreEqual(cvs, string.Join('|', hero.Cvs));
        Assert.AreEqual(weaponType, hero.WeaponType);
        Assert.AreEqual(moveType, hero.MoveType);
        Assert.AreEqual(color, hero.Color);
        Assert.AreEqual(origins, string.Join('|', hero.Origins));
    }

    [TestMethod]
    public void ExtractHeroInfo_ReturnsNullForSkillImage()
    {
        using var classifier = new HeroIconClassifier();
        Assert.IsNull(HeroInfoExtractor.ExtractHeroInfo(
            Path.Combine(s_resourceDirectory, "SkillDesc-01", "SkillDesc-00.png"), classifier));
    }

    [TestMethod]
    public void AddHeroToSqlite3Db_RestoresDeletedHeroesAndSkipsRegisteredOnes()
    {
        using var classifier = new HeroIconClassifier();
        var heroes = s_heroes
            .Select(x => (x.DbName, Info: HeroInfoExtractor.ExtractHeroInfo(GetImagePath(x.Image), classifier)!))
            .ToList();

        var path = Path.Combine(Path.GetTempPath(), $"feh-hero-test-{Guid.NewGuid():N}.sqlite3");
        try
        {
            File.Copy(Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3"), path);
            using var connection = new SqliteConnection($"Data Source={path}");
            connection.Open();

            foreach (var (dbName, extracted) in heroes)
            {
                var info = extracted;
                // 登録済みのデータは重複登録しない
                Assert.IsFalse(HeroInfoExtractor.AddHeroToSqlite3Db(info, path), dbName);

                var expected = ReadHero(connection, dbName);
                using (var delete = connection.CreateCommand())
                {
                    delete.CommandText = "DELETE FROM heroes WHERE name = @name";
                    delete.Parameters.AddWithValue("@name", dbName);
                    Assert.AreEqual(1, delete.ExecuteNonQuery());
                }

                // ロゴから出典を読めない場合は、残っている同名・同CVの英雄から補う
                if (info.Origins.Count == 0)
                    info = info with { Origins = HeroInfoExtractor.EstimateOriginsFromSqlite3Db(info, path) };

                // 同名の別バージョンが残っていても登録できる
                Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(info, path), dbName);
                Assert.IsFalse(HeroInfoExtractor.AddHeroToSqlite3Db(info, path), dbName);

                using var command = connection.CreateCommand();
                command.CommandText = "SELECT name, pure_name, illustrator, cv, weapon_type, move_type, type, origin FROM heroes ORDER BY id DESC LIMIT 1";
                using var reader = command.ExecuteReader();
                Assert.IsTrue(reader.Read());
                Assert.AreEqual(info.PureName, reader.GetString(0));
                Assert.AreEqual($"|{info.PureName}|", reader.GetString(1));
                // pure_name は手動で補正されることがあるため、それ以外の列を既存データと比べる
                Assert.AreEqual(string.Join(", ", expected), string.Join(", ", Enumerable.Range(2, 6).Select(reader.GetString)), dbName);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void AddHeroToSqlite3Db_DistinguishesVersionsByIllustrator()
    {
        var path = Path.Combine(Path.GetTempPath(), $"feh-hero-test-{Guid.NewGuid():N}.sqlite3");
        try
        {
            File.Copy(Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3"), path);
            // 二つ名が分からない場合。シグルド・伝承シグルド・総選挙シグルドは、名前・武器種・移動タイプがすべて同じ
            var hero = new HeroInfo("シグルド", ["新しい絵師"], ["森川智之"], "剣", "騎馬");
            CollectionAssert.IsSubsetOf(new[] { "シグルド", "伝承シグルド", "総選挙シグルド" },
                HeroInfoExtractor.FindRegisteredHero(hero, path).SameTypeHeroes.Select(x => x.Name).ToArray());
            Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(hero, path));

            // CVの読み方が違っても登録済みとみなす
            Assert.IsFalse(HeroInfoExtractor.AddHeroToSqlite3Db(hero with { Cvs = ["森川智乏"] }, path));
            // 神装のイラストレーターが追加されている場合や、全角・半角が違う場合も登録済みとみなす
            Assert.IsFalse(HeroInfoExtractor.AddHeroToSqlite3Db(new HeroInfo("セルジュ", ["ワダサチコ"], ["x"], "斧", "飛行"), path));
            Assert.IsFalse(HeroInfoExtractor.AddHeroToSqlite3Db(new HeroInfo("サーリャ", ["ＺＩＳ"], ["x"], "赤魔", "歩行"), path));
            // 性別を補った pure_name とも一致する
            Assert.IsFalse(HeroInfoExtractor.AddHeroToSqlite3Db(new HeroInfo("カムイ", ["bthx"], ["x"], "青竜", "歩行"), path));
            // 神装のイラストレーター（サーリャのＫｅＧ）が描いた別バージョンは、新しい英雄として登録する
            Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(new HeroInfo("サーリャ", ["KeG"], ["x"], "赤魔", "歩行"), path));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void FindRegisteredHero_DistinguishesVersionsByEpithet()
    {
        var path = Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3");
        string? Find(string name, string epithet, string illustrator, string weapon, string move) => HeroInfoExtractor
            .FindRegisteredHero(new HeroInfo(name, [illustrator], ["x"], weapon, move) { Epithet = epithet }, path).Registered?.Name;

        // 二つ名が一致すれば、イラストレーターの読み方は問わない
        Assert.AreEqual("伝承シグルド", Find("シグルド", "運命の聖騎士", "x", "剣", "騎馬"));
        Assert.AreEqual("総選挙シグルド", Find("シグルド", "未来に繋ぐ聖義", "x", "剣", "騎馬"));
        // 二つ名を読み間違えても、イラストレーターが同じなら登録済みとみなす
        Assert.AreEqual("子供エメリナ", Find("エメリナ", "心優しぎ聖女王", "8イチビ8", "杖", "歩行"));
        // イラストレーターまで同じ別バージョンも区別できる
        Assert.AreEqual("水着カスパル", Find("カスパル", "灼熱の猛特訓", "めか", "斧", "歩行"));
        Assert.IsNull(Find("カスパル", "新しい二つ名", "めか", "斧", "歩行"));
        // DBに二つ名がない英雄は、イラストレーターで判定する
        Assert.IsNull(Find("シグルド", "新しい二つ名", "x", "剣", "騎馬"));
    }

    [TestMethod]
    public void FindRegisteredHero_FindsEveryRegisteredHero()
    {
        var path = Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3");
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT name, pure_name, epithet, weapon_type, move_type FROM heroes
            WHERE epithet <> '' AND pure_name <> '' AND name NOT LIKE '%(敵)'
            """;
        using var reader = command.ExecuteReader();
        var count = 0;
        while (reader.Read())
        {
            var pureName = reader.GetString(1).Split('|', StringSplitOptions.RemoveEmptyEntries)[0];
            var hero = new HeroInfo(pureName, ["x"], ["x"], reader.GetString(3), reader.GetString(4)) { Epithet = reader.GetString(2) };
            Assert.AreEqual(reader.GetString(0), HeroInfoExtractor.FindRegisteredHero(hero, path).Registered?.Name);
            count++;
        }
        Assert.IsGreaterThan(1000, count);
    }

    /// <summary>背景の色が変わるだけで複数枚保存され、1枚だけ読むと「カビンー」「은 8」などになる画像。</summary>
    [TestMethod]
    [DataRow("camilla", "カミラ", "緑魔", "飛行", "水")]
    [DataRow("edelgard", "エーデルガルト", "斧", "重装", "火")]
    public void ExtractHeroInfos_MergesImagesOfSameHero(string prefix, string name, string weaponType, string moveType, string season)
    {
        var paths = Directory.GetFiles(Path.Combine(s_resourceDirectory, "SameHeroImages"), prefix + "*.png")
            .Order(StringComparer.Ordinal).ToList();
        Assert.IsGreaterThan(1, paths.Count);
        using var classifier = new HeroIconClassifier();

        var (usedNames, hero) = HeroInfoExtractor.ExtractHeroInfos(paths.Select(x => (ImageSource)x), classifier).Single();

        CollectionAssert.AreEqual(paths, usedNames.ToList());
        Assert.IsNotNull(hero);
        Assert.AreEqual(name, hero.PureName);
        Assert.IsTrue(hero.IsNameReliable);
        Assert.AreEqual(weaponType, hero.WeaponType);
        Assert.AreEqual(moveType, hero.MoveType);
        Assert.AreEqual(season, hero.Season);
    }

    [TestMethod]
    [DataRow("カビンー|カビラ|カミラ", "カミラ", "カミラ", 1)]
    [DataRow("カビンー|カビラ", "カミラ", "カビンー", 1)]
    [DataRow("口キ|口キ|ロキ", "ロキ", "ロキ", 1)]
    [DataRow("ヘイズルーン|ヘイズルーン|ヘイズ", "ヘイズ", "ヘイズルーン", 2)]
    [DataRow("アイク計|アイク|アイク", "", "アイク", 2)]
    public void HeroNameReader_VotesForKnownNames(string candidates, string knownName, string expected, int expectedCount)
    {
        Assert.AreEqual((expected, expectedCount), HeroNameReader.Vote(candidates.Split('|'), x => x == knownName));
    }

    [TestMethod]
    [DataRow("カミラ", "声優A", "絵師A", "緑魔", true)]
    [DataRow("カビンー", "声優A", "絵師A", "緑魔", true)]
    [DataRow("カミラ", "声優A", "絵師A", "無魔", true)]
    [DataRow("カビンー", "声優A", "絵師A", "無魔", false)]
    [DataRow("カミラ", "声優A", "別の人", "緑魔", false)]
    [DataRow("カミラ", "ほかの人", "絵師A", "緑魔", false)]
    public void IsSameHero_RequiresSameStaff(string name, string cv, string illustrator, string weaponType, bool expected)
    {
        static HeroInfoExtractor.HeroImage Create(string name, string cv, string illustrator, string weaponType) =>
            new("", [], default, [name], [cv], [illustrator], new IconMatch(weaponType, 1), new IconMatch("飛行", 1), new IconMatch("", 0));
        Assert.AreEqual(expected, HeroInfoExtractor.IsSameHero(
            [Create("カミラ", "声優A", "絵師A", "緑魔")], Create(name, cv, illustrator, weaponType)));
    }

    [TestMethod]
    public void AddHeroToSqlite3Db_RejectsUnreliableName()
    {
        var hero = new HeroInfo("カビンー", ["絵師"], ["声優"], "緑魔", "飛行") { IsNameReliable = false };
        Assert.ThrowsExactly<ArgumentException>(() => HeroInfoExtractor.AddHeroToSqlite3Db(hero, "unused.sqlite3"));
    }

    [TestMethod]
    [DataRow("風", "伝承レア", "|伝承風|", "伝承英雄ガチャ")]
    [DataRow("理", "神階レア", "|神階理|", "神階英雄ガチャ")]
    [DataRow("", "レア", null, null)]
    public void AddHeroToSqlite3Db_StoresSeason(string season, string name, string? specialType, string? howToGet)
    {
        var path = Path.Combine(Path.GetTempPath(), $"feh-hero-test-{Guid.NewGuid():N}.sqlite3");
        try
        {
            File.Copy(Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3"), path);
            var hero = new HeroInfo("レア", ["絵師"], ["声優"], "青竜", "歩行") { Epithet = "新しい二つ名", Season = season };
            Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(hero, path));
            Assert.IsFalse(HeroInfoExtractor.AddHeroToSqlite3Db(hero, path));

            using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name, pure_name, special_type, how_to_get FROM heroes ORDER BY id DESC LIMIT 1";
            using var reader = command.ExecuteReader();
            Assert.IsTrue(reader.Read());
            Assert.AreEqual(name, reader.GetString(0));
            Assert.AreEqual("|レア|", reader.GetString(1));
            Assert.AreEqual(specialType, reader.IsDBNull(2) ? null : reader.GetString(2));
            Assert.AreEqual(howToGet, reader.IsDBNull(3) ? null : reader.GetString(3));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void AddHeroToSqlite3Db_StoresEpithet()
    {
        var path = Path.Combine(Path.GetTempPath(), $"feh-hero-test-{Guid.NewGuid():N}.sqlite3");
        try
        {
            File.Copy(Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3"), path);
            var hero = new HeroInfo("レア", ["鳴瀬うろこ"], ["井上喜久子"], "青竜", "歩行") { Epithet = "最後の眷属" };
            Assert.IsTrue(HeroInfoExtractor.AddHeroToSqlite3Db(hero, path));
            Assert.IsFalse(HeroInfoExtractor.AddHeroToSqlite3Db(hero, path));
            var (registered, others) = HeroInfoExtractor.FindRegisteredHero(hero, path);
            Assert.AreEqual(new RegisteredHero("レア", "最後の眷属", "鳴瀬うろこ") { Id = registered!.Id }, registered);
            Assert.IsEmpty(others);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void FindTitle_UsesCharacterOriginsWhenAmbiguous()
    {
        Assert.AreEqual("封印の剣", HeroOriginDetector.FindTitle(["口口の剣"], ["封印の剣"]).Origin);
        Assert.AreEqual("", HeroOriginDetector.FindTitle(["口口の剣"], ["封印の剣", "烈火の剣"]).Origin);
        // はっきり読めた場合はロゴを優先する
        Assert.AreEqual("烈火の剣", HeroOriginDetector.FindTitle(["烈火の剣"], ["封印の剣"]).Origin);
    }

    [TestMethod]
    public void Color_MatchesAllRegisteredHeroes()
    {
        using var connection = OpenHeroDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT weapon_type, type FROM heroes";
        using var reader = command.ExecuteReader();
        var count = 0;
        while (reader.Read())
        {
            var weaponType = reader.GetString(0);
            Assert.AreEqual(reader.GetString(1), new HeroInfo("", [], [], weaponType).Color, weaponType);
            count++;
        }
        Assert.AreEqual(24, count);
    }

    [TestMethod]
    [DataRow("ルフレ", "沢城みゆき", "覚醒")]
    [DataRow("サナキ", "存在しない声優", "")]
    public void EstimateOriginsFromSqlite3Db_UsesSameNameAndCv(string name, string cv, string expected)
    {
        var origins = HeroInfoExtractor.EstimateOriginsFromSqlite3Db(
            new HeroInfo(name, [], [cv]), Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3"));
        Assert.AreEqual(expected, string.Join('|', origins));
    }

    [TestMethod]
    [DataRow("生!党醒", "覚醒")]
    [DataRow("故章の器", "紋章の謎")]
    [DataRow("新・紋章の謎", "新・紋章の謎")]
    [DataRow("烈大の剣", "烈火の剣")]
    [DataRow("口口の剣", "")] // 封印の剣と烈火の剣を区別できない
    [DataRow("ファイアーエムフレム", "")]
    [DataRow("FIREEMBLEM", "")]
    [DataRow("FIRE EMBLEM if", "if")]
    [DataRow("FIRE EMBLEM Echoes", "Echoes")]
    [DataRow("無双 風花雪月", "無双 風花雪月")]
    [DataRow("招花完维安控气常歸", "")]
    public void FindTitle_CorrectsMisreadTitles(string text, string expected)
    {
        Assert.AreEqual(expected, HeroOriginDetector.FindTitle([text]).Origin);
    }

    [TestMethod]
    public void FindTitle_RecognizesEveryOriginInDatabase()
    {
        using var connection = OpenHeroDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT origin FROM heroes WHERE origin <> '' AND origin NOT LIKE '%|%'";
        using var reader = command.ExecuteReader();
        var count = 0;
        while (reader.Read())
        {
            var origin = reader.GetString(0);
            Assert.AreEqual(origin, HeroOriginDetector.FindTitle([origin]).Origin);
            count++;
        }
        Assert.IsGreaterThan(10, count);
    }

    [TestMethod]
    public void AddHeroToSqlite3Db_RejectsUnknownIcon()
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            HeroInfoExtractor.AddHeroToSqlite3Db(new HeroInfo("マルス", ["絵師"], ["声優"], "剣", ""), "unused.sqlite3"));
    }

    [TestMethod]
    public void ParseLines_HandlesInlineWithAndSpaces()
    {
        var result = HeroInfoExtractor.ParseLines(
        [
            CreateLine("ファイアーエムブレム", 10, 30),
            CreateLine("マ ル ス", 100, 160),
            CreateLine("CV：緑川 光 with 小林ゆう", 200, 230),
            CreateLine("イラスト：Daisuke Izuka", 250, 280),
        ]);

        Assert.IsNotNull(result);
        var hero = result.Value.Hero;
        Assert.AreEqual("マルス", hero.PureName);
        CollectionAssert.AreEqual(new[] { "緑川光", "小林ゆう" }, hero.Cvs.ToArray());
        CollectionAssert.AreEqual(new[] { "Daisuke Izuka" }, hero.Illustrators.ToArray());
        Assert.AreEqual(100, result.Value.NameBounds.Top);
    }

    private static string GetImagePath(string image) => Path.Combine(s_resourceDirectory, "HeroImages", image);

    private static SqliteConnection OpenHeroDatabase()
    {
        var connection = new SqliteConnection($"Data Source={Path.Combine(s_resourceDirectory, "feh-heroes.sqlite3")};Mode=ReadOnly");
        connection.Open();
        return connection;
    }

    private static string[] ReadHero(SqliteConnection connection, string name)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT illustrator, cv, weapon_type, move_type, type, origin FROM heroes WHERE name = @name";
        command.Parameters.AddWithValue("@name", name);
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read());
        return Enumerable.Range(0, 6).Select(reader.GetString).ToArray();
    }

    private static Line CreateLine(string text, float top, float bottom) => new()
    {
        Text = text, X1 = 0, Y1 = top, X2 = 200, Y2 = top, X3 = 200, Y3 = bottom, X4 = 0, Y4 = bottom,
    };
}
