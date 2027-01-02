using FehDialogExtractor.Sevices;

namespace FehVideoOcrTest;

/// <summary>動画から直接取り出した 1080x1920 の画像でも、画面のキャプチャと同じように抽出できることを確認する。</summary>
[TestClass]
public class LargeSkillImageTests
{
    [TestMethod]
    [DataRow("Large-00.png", new[] { "隠棲のブレス" }, new[] { "武器" }, new[] { -1 }, new[] { 16 },
        new[] { "自分の最初の追撃前に奥義発動カウント-2" })]
    [DataRow("Large-01.png", new[] { "宝杯の儀" }, new[] { "奥義" }, new[] { 5 }, new[] { -1 },
        new[] { "ボーナスキャラなどを除いた魔防の値)" })]
    [DataRow("Large-02.png", new[] { "攻守魔の竜尾", "長距離ブレス", "守魔信念・治癒" },
        new[] { "パッシブA", "パッシブB", "パッシブC" }, new[] { -1, -1, -1 }, new[] { -1, -1, -1 },
        new[] { "(待ち伏せ、攻め立て等)無効", "【スタイル】:長距離ブレス", "最初に受けた攻撃と2回攻撃のダメージ-5" })]
    public void ExtractSKillInfos_ReadsLargeImages(string fileName, string[] names, string[] types, int[] counts, int[] mights,
        string[] descriptionEnds)
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Resources/SkillDesc-04", fileName));

        Assert.IsTrue(SkillInfoExtractor.ExaminesIsSkillInfoImage(path));
        var skills = SkillInfoExtractor.ExtractSKillInfos(path);

        CollectionAssert.AreEqual(names, skills.Select(x => x.name).ToArray());
        CollectionAssert.AreEqual(types, skills.Select(x => x.type).ToArray());
        CollectionAssert.AreEqual(counts, skills.Select(x => x.count).ToArray());
        CollectionAssert.AreEqual(mights, skills.Select(x => x.might).ToArray());
        // 途中で別のメッセージに分かれると、説明文が最後まで入らない
        for (var i = 0; i < descriptionEnds.Length; i++)
            Assert.EndsWith(descriptionEnds[i], skills[i].description);
    }
}
