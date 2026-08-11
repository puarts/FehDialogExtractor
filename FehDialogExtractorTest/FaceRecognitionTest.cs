using System.Drawing;
using FehDialogExtractor.Sevices;

namespace FehDialogExtractorTest;

[TestClass]
public class FaceRecognitionTest
{
    [TestMethod]
    public void ExtractFacesFromFolder_SavesDetectedFaceImageToTemporaryFolder()
    {
        var sourceDirectoryPath = Path.Combine(AppContext.BaseDirectory, "Resources", "FaceRecognitionInputImages");
        var outputDirectoryPath = Path.Combine(Path.GetTempPath(), $"FaceRecognitionOutput-{Guid.NewGuid():N}");

        try
        {
            Assert.IsTrue(Directory.Exists(sourceDirectoryPath), $"顔認識入力フォルダが見つかりません: {sourceDirectoryPath}");

            var imageFilePaths = Directory.GetFiles(sourceDirectoryPath, "*.*", SearchOption.AllDirectories);
            Assert.IsNotEmpty(imageFilePaths, "顔認識入力フォルダに画像が見つかりませんでした。");

            var service = new FaceRecognitionService();
            var savedFaceCount = service.ExtractFacesFromFolder(
                sourceDirectoryPath,
                outputDirectoryPath);

            var savedFiles = Directory.GetFiles(outputDirectoryPath, "*.png", SearchOption.TopDirectoryOnly);
            Assert.IsGreaterThan(0, savedFaceCount, "顔画像が保存されませんでした。");
            Assert.IsNotEmpty(savedFiles, "保存された顔画像ファイルが見つかりませんでした。");
            Assert.IsGreaterThan(0, new FileInfo(savedFiles[0]).Length);
        }
        finally
        {
            if (Directory.Exists(outputDirectoryPath))
            {
                Directory.Delete(outputDirectoryPath, recursive: true);
            }
        }
    }
}
