using FehOcr.Common;

namespace FehDialogExtractorTest;

[TestClass]
public class WebCaptureServiceTests
{
    [TestMethod]
    public void CalculateCorrelation_HandlesIdenticalAndOppositeFrames()
    {
        byte[] first = [0, 40, 100, 200];
        byte[] opposite = [200, 160, 100, 0];
        Assert.AreEqual(1.0, WebCaptureService.CalculateCorrelation(first, first, true, 4), 0.000001);
        Assert.AreEqual(-1.0, WebCaptureService.CalculateCorrelation(first, opposite, true, 4), 0.000001);
    }

    [TestMethod]
    public void CalculateCorrelation_HandlesConstantEmptyAndDifferentSizedFrames()
    {
        Assert.AreEqual(1.0, WebCaptureService.CalculateCorrelation([42, 42], [42, 42], true, 2));
        Assert.AreEqual(0.0, WebCaptureService.CalculateCorrelation([42, 42], [43, 43], true, 2));
        Assert.AreEqual(0.0, WebCaptureService.CalculateCorrelation([], [], false, 1));
        Assert.AreEqual(0.0, WebCaptureService.CalculateCorrelation([1], [1, 2], false, 1));
    }

    [TestMethod]
    public void CalculateCorrelation_UsesRequestedSampling()
    {
        byte[] first = [0, 5, 50, 5, 100, 5, 200, 5];
        byte[] second = [0, 250, 50, 250, 100, 250, 200, 250];
        Assert.AreEqual(1.0, WebCaptureService.CalculateCorrelation(first, second, false, 4), 0.000001);
        Assert.IsTrue(WebCaptureService.CalculateCorrelation(first, second, true, 4) < 0.99);
    }

    [TestMethod]
    public void ResolveDirectory_CreatesAndReturnsTrimmedCustomPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"feh-capture-test-{Guid.NewGuid():N}");
        try
        {
            Assert.AreEqual(directory, WebCaptureService.ResolveDirectory($" {directory} "));
            Assert.IsTrue(Directory.Exists(directory));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }
}
