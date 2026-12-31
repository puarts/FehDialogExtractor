using FehDialogExtractor.Utilities;
using static FehDialogExtractor.Utilities.WindowPlacement;

namespace FehDialogExtractorTest
{
    [TestClass]
    public class WindowPlacementTests
    {
        private static readonly NativeRect[] WorkAreas =
        [
            new(0, 0, 1920, 1040),
            new(-1280, -100, 0, 924)
        ];

        [TestMethod]
        [DataRow(100, 100, 1000, 700, true)]
        [DataRow(-1100, 100, -200, 700, true)]
        [DataRow(2000, 100, 2900, 700, false)]
        [DataRow(-3000, 100, -2100, 700, false)]
        [DataRow(100, -700, 1000, -100, false)]
        [DataRow(100, 1040, 1000, 1640, false)]
        [DataRow(100, -40, 1000, 560, false)]
        [DataRow(-20, 100, 880, 700, true)]
        [DataRow(100, 1008, 1000, 1608, false)]
        public void IsTitleBarVisible_ChecksAllMonitorWorkAreas(int left, int top, int right, int bottom, bool expected)
        {
            Assert.AreEqual(expected, IsTitleBarVisible(new NativeRect(left, top, right, bottom), WorkAreas));
        }

        [TestMethod]
        public void CenterInWorkArea_PreservesSizeAndCentersWindow()
        {
            var position = CenterInWorkArea(new NativeRect(2000, 100, 2900, 700), WorkAreas[0]);

            Assert.AreEqual((510, 220), position);
        }

        [TestMethod]
        public void CenterInWorkArea_AlignsOversizedWindowToWorkAreaOrigin()
        {
            var position = CenterInWorkArea(new NativeRect(0, 0, 2000, 1500), WorkAreas[1]);

            Assert.AreEqual((-1280, -100), position);
        }
    }
}
