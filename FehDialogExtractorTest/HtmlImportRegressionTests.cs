using FehDialogExtractor.Sevices;
using Microsoft.Data.Sqlite;

namespace FehDialogExtractorTest;

[TestClass]
public class HtmlImportRegressionTests
{
    private const string TopicUrl = "https://shadows.nintendo.com/ja-JP/topics/281/index.html";
    private const string LedaHtml = """
        <p>「<strong>幽弦の奏者　レダ</strong>」を解放</p>
        <p>2026/9/18</p>
        <h3>幽弦の奏者　レダ</h3>
        <p>属性・武器：弓（<span>緑属性</span>）　タイプ：飛行タイプ<br>
        光 HP：80　攻撃：24<br>闇 HP：260　攻撃：24</p>
        <h3>専用魔法</h3>
        <h4>「パフォーマンスEX」</h4>
        <p>効果：攻撃力30%増加<br>範囲：自分中心<br>次の魔法使用までの時間：1秒（1回きり）</p>
        <h3>所持魔法</h3>
        <h4>「ダークウインド・ワープ+（飛行専用）」</h4>
        <p>効果：50ダメージ（緑）<br>範囲：1x1マス<br>次の魔法使用までの時間：4秒（1回きり）</p>
        """;

    [TestMethod]
    public void ImportTopicHtml_RegistersDiscipleFromHeadingAndMagics()
    {
        using var connection = CreateDatabase();
        FeShadowsHtmlToDatabaseImporter.ImportTopicHtml(connection, LedaHtml, TopicUrl);
        FeShadowsHtmlToDatabaseImporter.ImportTopicHtml(connection, LedaHtml, TopicUrl);

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, epithet, class, color, weapon_type, magics, release_date, hp_lv1, atk_lv1, hp_shadow_lv1 FROM disciples";
        using (var reader = command.ExecuteReader())
        {
            Assert.IsTrue(reader.Read());
            Assert.AreEqual("レダ", reader.GetString(0));
            Assert.AreEqual("幽弦の奏者", reader.GetString(1));
            Assert.AreEqual("飛行", reader.GetString(2));
            Assert.AreEqual("緑", reader.GetString(3));
            Assert.AreEqual("弓", reader.GetString(4));
            Assert.AreEqual("|パフォーマンスEX|ダークウインド・ワープ+(飛行専用)|", reader.GetString(5));
            Assert.AreEqual("2026-09-18", reader.GetString(6));
            Assert.AreEqual(80L, reader.GetInt64(7));
            Assert.AreEqual(24L, reader.GetInt64(8));
            Assert.AreEqual(260L, reader.GetInt64(9));
            Assert.IsFalse(reader.Read());
        }

        command.CommandText = "SELECT name, release_date, exclusive_to FROM magics ORDER BY name";
        using var magicReader = command.ExecuteReader();
        Assert.IsTrue(magicReader.Read());
        Assert.AreEqual("ダークウインド・ワープ+(飛行専用)", magicReader.GetString(0));
        Assert.AreEqual("2026-09-18", magicReader.GetString(1));
        Assert.AreEqual("|飛行|", magicReader.GetString(2));
        Assert.IsTrue(magicReader.Read());
        Assert.AreEqual("パフォーマンスEX", magicReader.GetString(0));
        Assert.AreEqual("2026-09-18", magicReader.GetString(1));
        Assert.IsFalse(magicReader.Read());
    }

    [TestMethod]
    public void ImportTopicHtml_PrefersExistingDiscipleFormat()
    {
        using var connection = CreateDatabase();
        const string html = """
            <p>使徒「慈愛の共鳴者　セリカ」</p>
            <h3>別の 人物</h3><p>属性・武器：書（赤属性） タイプ：攻撃タイプ</p>
            """;
        FeShadowsHtmlToDatabaseImporter.ImportTopicHtml(connection, html, TopicUrl);

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, epithet FROM disciples";
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read());
        Assert.AreEqual("セリカ", reader.GetString(0));
        Assert.AreEqual("慈愛の共鳴者", reader.GetString(1));
        Assert.IsFalse(reader.Read());
    }

    [TestMethod]
    public void ImportTopicHtml_RejectsUnrelatedHeadingWithoutWritingMagics()
    {
        using var connection = CreateDatabase();
        const string html = """
            <h3>無関係な 見出し</h3><p>属性・武器：弓（緑属性）</p>
            <h4>「テストEX」</h4><p>効果：50ダメージ 次の魔法使用までの時間：1秒</p>
            """;
        var exception = Assert.ThrowsExactly<InvalidOperationException>(
            () => FeShadowsHtmlToDatabaseImporter.ImportTopicHtml(connection, html, TopicUrl));
        StringAssert.Contains(exception.Message, TopicUrl);

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM disciples) + (SELECT COUNT(*) FROM magics)";
        Assert.AreEqual(0L, (long)command.ExecuteScalar()!);
    }

    [TestMethod]
    public void ImportTopicHtml_RegistersTwoFormMagicAsSingleMagic()
    {
        using var connection = CreateDatabase();
        const string html = """
            <p>使徒「<span>剣霊　漆黒の騎士</span>」</p>
            <h4>「ブラックルナEX」</h4>
            <p>【<span class="color_blue">光の姿で使用</span>】<br>効果：受ける攻撃ダメージ+50%＜永続＞<br>60ダメージ（赤）<br>範囲：1x1マス<br>次の魔法使用までの時間：5秒</p>
            <p></p>
            <p>【<span class="color_red">闇の姿で使用</span>】<br>効果：受ける攻撃魔法ダメージ+20%（3ターン）<br>45ダメージ（赤）<br>範囲：1x1マス<br>次の魔法使用までの時間：5秒<br><span>※ 継続ダメージには効果がありません。</span></p>
            <h4>「テスト」</h4>
            <p>効果：10ダメージ（青）<br>次の魔法使用までの時間：1秒</p>
            """;
        FeShadowsHtmlToDatabaseImporter.ImportTopicHtml(connection, html, TopicUrl);

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT magics FROM disciples";
        Assert.AreEqual("|ブラックルナEX|テスト|", command.ExecuteScalar());

        command.CommandText = "SELECT description, type, color, cool_time FROM magics WHERE name = 'ブラックルナEX'";
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read());
        Assert.AreEqual(
            "【光の姿で使用】\n受ける攻撃ダメージ+【50】%＜永続＞ 【60】ダメージ（赤）\n範囲：1x1マス\n次の魔法使用までの時間：5秒\n\n"
            + "【闇の姿で使用】\n受ける攻撃魔法ダメージ+【20】%（3ターン） 【45】ダメージ（赤）\n範囲：1x1マス\n次の魔法使用までの時間：5秒",
            reader.GetString(0));
        Assert.AreEqual("専用", reader.GetString(1));
        Assert.AreEqual("赤", reader.GetString(2));
        Assert.AreEqual("5", reader.GetString(3));
        Assert.IsFalse(reader.Read());
    }

    private static SqliteConnection CreateDatabase()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE disciples (name TEXT, epithet TEXT, class TEXT, color TEXT, weapon_type TEXT,
                magics TEXT, release_date TEXT, how_to_get TEXT, hp_lv1 INTEGER, atk_lv1 INTEGER, hp_shadow_lv1 INTEGER);
            CREATE TABLE magics (name TEXT, description TEXT, type TEXT, color TEXT, cool_time TEXT,
                use_limit TEXT, release_date TEXT, exclusive_to TEXT);
            """;
        command.ExecuteNonQuery();
        return connection;
    }
}
