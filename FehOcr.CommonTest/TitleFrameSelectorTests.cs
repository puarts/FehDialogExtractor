using FehOcr.Common;

namespace FehOcr.CommonTest;

[TestClass]
public class TitleFrameSelectorTests
{
    private static readonly byte[] s_titleA = [0, 90, 10, 80, 0, 70];
    private static readonly byte[] s_titleB = [90, 0, 80, 10, 70, 0];

    [TestMethod]
    public void SelectsClearestFramePerTitle()
    {
        // 文字の強さが最も大きいフレームを選ぶ
        CollectionAssert.AreEqual(new[] { "2", "6" }, Select(
            (s_titleA, 60), (s_titleA, 80), (s_titleA, 100), (s_titleA, 70), (s_titleB, 60), (s_titleB, 61), (s_titleB, 62)));
    }

    [TestMethod]
    public void IgnoresShortOrWeakTitles()
    {
        Assert.IsEmpty(Select((s_titleA, 100), (s_titleA, 100), (s_titleB, 100), (s_titleB, 100)));
        Assert.IsEmpty(Select((s_titleA, 20), (s_titleA, 20), (s_titleA, 20), (s_titleA, 20)));
    }

    [TestMethod]
    public void Reset_IgnoresTitleSavedByOtherSelector()
    {
        var selector = new TitleFrameSelector(TitleFrameSelector.KindTop);
        for (var i = 0; i < 4; i++)
            Assert.IsNull(selector.Add(new CapturedFrame([], [], $"{i}"), s_titleA, 100));
        selector.Reset();
        Assert.IsNull(selector.Complete());
    }

    private static string[] Select(params (byte[] Edges, double Strength)[] frames)
    {
        var selector = new TitleFrameSelector(TitleFrameSelector.KindTop);
        return frames
            .Select((x, index) => selector.Add(new CapturedFrame([], [], index.ToString()), x.Edges, x.Strength))
            .ToList()
            .Append(selector.Complete())
            .Where(x => x != null)
            .Select(x => x!.Name)
            .ToArray();
    }
}
