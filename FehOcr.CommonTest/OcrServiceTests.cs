using FehDialogExtractor.Sevices;

namespace FehOcr.CommonTest;

[TestClass]
public class OcrServiceTests
{
    [TestMethod]
    public void MicrofostOcrTest()
    {
        var svc = new OcrService();
        var samplePath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor/Samples", "SampleImage2.jpg");
        samplePath = Path.GetFullPath(samplePath);

        var recognized = svc.ExtractTextFromImageWinRt(samplePath);
        Console.WriteLine(recognized);
    }
}
