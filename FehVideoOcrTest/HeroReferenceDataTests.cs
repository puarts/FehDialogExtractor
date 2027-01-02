using FehVideoOcr;
using Microsoft.Data.Sqlite;

namespace FehVideoOcrTest;

[TestClass]
public class HeroReferenceDataTests
{
    private string _directory = "";
    private HeroReferenceData _data = null!;

    [TestInitialize]
    public void Initialize()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"feh-reference-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        CreateDatabase(HeroReferenceData.StaffFileName, """
            CREATE TABLE staff (name TEXT, name_jp TEXT, charge TEXT);
            INSERT INTO staff VALUES
                ('武内駿輔', '', '|Voice Cast (Japanese)|'),
                ('近藤隆', '', '|Voice Cast (Japanese)|'),
                ('平川大輔', NULL, '|Voice Cast (Japanese)|'),
                ('浪川大輔', NULL, '|Voice Cast (Japanese)|'),
                ('Daisuke Izuka', '', '|Illustration|'),
                ('п猫R', '', '|Illustration|'),
                ('いちかわはる', '', '|Illustration|'),
                ('いちかわなつ', '', '|Director|');
            """);
        CreateDatabase(HeroReferenceData.OriginalHeroesFileName, """
            CREATE TABLE original_heroes (name TEXT, series TEXT);
            INSERT INTO original_heroes VALUES
                ('ルフレ男', '|覚醒|'), ('ルフレ女', '|覚醒|'), ('ルフレ女', '|シャドウズ|'),
                ('アルム', '|Echoes|外伝|'),
                ('シーダ', '|暗黒竜と光の剣|紋章の謎|'),
                ('シーマ', '|紋章の謎|'),
                ('ルキナ', '|覚醒|'), ('ルキノ', '|蒼炎の軌跡|暁の女神|'),
                ('謎の人物', NULL);
            """);
        _data = HeroReferenceData.Load(_directory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    [TestMethod]
    [DataRow("武内駿幅", "武内駿輔", "補正")]
    [DataRow("武内駿輔", "武内駿輔", "")]
    [DataRow("近藤唯", "近藤唯", "似た名前: 近藤隆")] // 実在の別人なので補正しない
    [DataRow("口川大輔", "口川大輔", "似た名前: 平川大輔、浪川大輔")] // 1人に決まらない
    [DataRow("新人声優", "新人声優", "未登録")]
    public void Correct_CorrectsVoiceActorOnlyWhenCertain(string cv, string expected, string expectedNote)
    {
        var hero = _data.Correct(new HeroInfo("ルキナ", ["п猫R"], [cv]) { Origins = ["覚醒"] });
        Assert.AreEqual(expected, hero.Cvs.Single());
        if (expectedNote == "")
            Assert.IsEmpty(hero.Notes);
        else
            Assert.Contains(expectedNote, hero.Notes.Single());
    }

    [TestMethod]
    [DataRow("DaisukeIzuka", "Daisuke Izuka")]
    [DataRow("п猫Ｒ", "п猫R")]
    [DataRow("いちかわはろ", "いちかわはる")]
    public void Correct_UsesRegisteredIllustratorNotation(string illustrator, string expected)
    {
        Assert.AreEqual(expected, _data.Correct(new HeroInfo("ルキナ", [illustrator], ["近藤隆"])).Illustrators.Single());
    }

    [TestMethod]
    [DataRow("ルフレ", "", "ルフレ", "覚醒")] // 男女をまとめ、ゲスト出演作品は除く
    [DataRow("アルム", "", "アルム", "Echoes")] // 「外伝」は「Echoes」として扱う
    [DataRow("シーダ", "", "シーダ", "")] // 複数の作品に登場するので決められない
    [DataRow("シータ", "暗黒竜と光の剣", "シーダ", "暗黒竜と光の剣")]
    [DataRow("シータ", "", "シータ", "")] // シーダとシーマを区別できない
    [DataRow("ルキ十", "覚醒", "ルキナ", "覚醒")]
    [DataRow("新キャラ", "", "新キャラ", "")]
    public void Correct_CorrectsNameAndOrigin(string name, string origin, string expectedName, string expectedOrigin)
    {
        var hero = _data.Correct(new HeroInfo(name, [], []) { Origins = origin == "" ? [] : [origin] });
        Assert.AreEqual(expectedName, hero.PureName);
        Assert.AreEqual(expectedOrigin, string.Join('|', hero.Origins));
    }

    [TestMethod]
    public void Correct_WarnsWhenLogoConflictsWithCharacter()
    {
        var hero = _data.Correct(new HeroInfo("アルム", [], []) { Origins = ["覚醒"] });
        Assert.AreEqual("覚醒", hero.Origins.Single());
        Assert.Contains("一致しません", hero.Notes.Single());
    }

    [TestMethod]
    public void Load_DoesNothingWithoutDatabases()
    {
        var hero = new HeroInfo("シータ", ["いちかわはろ"], ["武内駿幅"]);
        var corrected = HeroReferenceData.Load(Path.Combine(_directory, "missing")).Correct(hero);
        Assert.AreEqual("シータ", corrected.PureName);
        Assert.AreEqual("武内駿幅", corrected.Cvs.Single());
        Assert.IsEmpty(corrected.Notes);
    }

    private void CreateDatabase(string fileName, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_directory, fileName)}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
