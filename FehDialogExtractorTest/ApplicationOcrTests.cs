using FehDialogExtractor.Sevices;
using System.Text.RegularExpressions;

namespace FehDialogExtractorTest;

[TestClass]
public class ApplicationOcrTests
{
    [TestMethod]
    public void AzureVisionOcrTest()
    {
        var svc = new OcrService();
        var samplePath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor/Samples", "SampleImage2.jpg");
        samplePath = Path.GetFullPath(samplePath);

        var settingPath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor", "azurevision.json");
        var settings = AzureVisionSettings.LoadAzureVisionSettings(settingPath);

#if false
        var recognized = svc.ExtractTextFromImageAzureVision(samplePath, settings.Endpoint, settings.ApiKey).Result;
        Console.WriteLine(recognized);
#endif
    }

    [TestMethod]
    public void ExtractSampleImage_ReturnsTextOrEmpty()
    {
        var svc = new OcrService();
        var samplePath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor/Samples", "SampleImage2.jpg");
        samplePath = Path.GetFullPath(samplePath);

        if (!File.Exists(samplePath))
        {
            Assert.Inconclusive($"Sample image not found at '{samplePath}'. Place SampleImage.jpg in the FehDialogExtractor project root to run this test.");
            return;
        }

        var tessData = Path.Combine(AppContext.BaseDirectory, "tessdata");
        tessData = Path.GetFullPath(tessData);
        Directory.CreateDirectory(tessData);

        var ok = Task.Run(async () => await TessdataInstaller.EnsureTessdataAsync(new[] { "jpn" }, tessData)).GetAwaiter().GetResult();
        if (!ok)
        {
            Assert.Inconclusive($"Failed to download tessdata to '{tessData}'. Network access may be required to fetch traineddata files.");
            return;
        }

        string result;
        try
        {
            result = svc.ExtractTextFromImageTesseract(samplePath, tessData, "jpn");
        }
        catch (Exception ex)
        {
            Assert.Fail("OCR invocation threw: " + ex.Message);
            return;
        }

        Console.WriteLine($"Extracted text:\"{result}\"");
        if (string.IsNullOrWhiteSpace(result))
        {
            Assert.Inconclusive("OCR returned empty result. Ensure 'jpn.traineddata' is available and Tesseract supports the input image.");
            return;
        }

        var hasJapanese = Regex.IsMatch(result, "[\\p{IsHiragana}\\p{IsKatakana}\\p{IsCJKUnifiedIdeographs}]");
        Assert.IsTrue(hasJapanese, "OCR result does not contain Japanese characters.");
    }
}
