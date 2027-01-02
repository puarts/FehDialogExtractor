using FehOcr.Common;

namespace FehOcr.CommonTest;

[TestClass]
public class StableFrameSelectorTests
{
    private static readonly byte[] s_sceneA = [0, 40, 100, 200];
    private static readonly byte[] s_sceneB = [200, 160, 100, 0];
    private static readonly byte[] s_sceneC = [0, 200, 0, 200];

    [TestMethod]
    public void SelectsOneFramePerStableScene()
    {
        // B は1枚しか続かないので、切り替わりの途中とみなして保存しない
        CollectionAssert.AreEqual(new[] { "0", "4" }, Select(s_sceneA, s_sceneA, s_sceneA, s_sceneB, s_sceneC, s_sceneC));
    }

    [TestMethod]
    public void SelectsNothingWithoutStableScene()
    {
        Assert.IsEmpty(Select());
        Assert.IsEmpty(Select(s_sceneA));
        Assert.IsEmpty(Select(s_sceneA, s_sceneB, s_sceneC));
    }

    [TestMethod]
    [DataRow("ig0ClMWhmQw", 75500L, "ig0ClMWhmQw-00-01-15-500")]
    [DataRow("", 3600000L, "video-01-00-00-000")]
    public void GetFrameName_UsesVideoPosition(string videoId, long position, string expected)
    {
        Assert.AreEqual(expected, VideoCaptureService.GetFrameName(videoId, position));
    }

    private static string[] Select(params byte[][] scenes)
    {
        var selector = new StableFrameSelector();
        return scenes
            .Select((pixels, index) => selector.Add(new CapturedFrame([], pixels, index.ToString()), 0.9, true, 4))
            .ToList()
            .Append(selector.Complete())
            .Where(x => x != null)
            .Select(x => x!.Name)
            .ToArray();
    }
}
