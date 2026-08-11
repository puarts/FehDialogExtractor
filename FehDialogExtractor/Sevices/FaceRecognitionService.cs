using Emgu.CV;
using Emgu.CV.CvEnum;
using System.Drawing;
using System.IO;

namespace FehDialogExtractor.Sevices;

public sealed class FaceRecognitionService
{
    public int ExtractFacesFromFolder(
        string sourceFolderPath,
        string outputFolderPath,
        Action<string>? writeLog = null,
        Action<string>? writeError = null,
        Func<Mat, Rectangle[]>? detectFaces = null)
    {
        Directory.CreateDirectory(outputFolderPath);
        using var classifier = detectFaces == null
            ? new CascadeClassifier(ResolveFaceCascadeFilePath())
            : null;
        var imageFilePaths = Directory
            .EnumerateFiles(sourceFolderPath, "*.*", SearchOption.AllDirectories)
            .Where(IsSupportedImageFile)
            .ToArray();

        if (imageFilePaths.Length == 0)
        {
            writeLog?.Invoke("顔認識対象の画像が見つかりませんでした。");
            return 0;
        }

        var savedFaceCount = 0;
        foreach (var imageFilePath in imageFilePaths)
        {
            try
            {
                using var image = CvInvoke.Imread(imageFilePath, ImreadModes.ColorBgr);
                if (image.IsEmpty)
                {
                    writeError?.Invoke($"画像を読み込めませんでした: {imageFilePath}");
                    continue;
                }

                using var gray = new Mat();
                CvInvoke.CvtColor(image, gray, ColorConversion.Bgr2Gray);
                CvInvoke.EqualizeHist(gray, gray);
                var faces = detectFaces?.Invoke(gray)
                    ?? classifier!.DetectMultiScale(gray, 1.1, 4, new Size(30, 30));
                if (faces.Length == 0)
                {
                    writeLog?.Invoke($"顔なし: {imageFilePath}");
                    continue;
                }

                var fileNameBase = BuildFaceOutputFileNameBase(sourceFolderPath, imageFilePath);
                const double saveRectScale = 1.5; // 顔検出矩形の拡大率
                const double saveRectYOffsetScale = 1.5;
                for (var i = 0; i < faces.Length; i++)
                {
                    var saveRect = new Rectangle(
                        faces[i].X - (int)(faces[i].Width * (saveRectScale - 1.0) * 0.5),
                        faces[i].Y - (int)(faces[i].Height * (saveRectScale - 1.0) * 0.5 * saveRectYOffsetScale),
                        (int)(faces[i].Width * saveRectScale),
                        (int)(faces[i].Height * saveRectScale));
                    using var faceImage = new Mat(image, saveRect);
                    var outputFilePath = Path.Combine(outputFolderPath, $"{fileNameBase}-face-{i + 1:00}.png");
                    CvInvoke.Imwrite(outputFilePath, faceImage);
                    savedFaceCount++;
                }

                writeLog?.Invoke($"顔検出: {imageFilePath} ({faces.Length}件)");
            }
            catch (Exception exception)
            {
                writeError?.Invoke($"顔認識に失敗しました: {imageFilePath} - {exception.Message}");
            }
        }

        writeLog?.Invoke($"顔画像保存数: {savedFaceCount}");
        return savedFaceCount;
    }

    private static string ResolveFaceCascadeFilePath()
    {
        var cascadeFileNames = new[]
        {
            "lbpcascade_animeface.xml",
            "haarcascade_frontalface_default.xml",
        };

        foreach (var cascadeFileName in cascadeFileNames)
        {
            var preferredPaths = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, cascadeFileName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "Cascades", cascadeFileName),
            };

            foreach (var preferredPath in preferredPaths)
            {
                if (File.Exists(preferredPath))
                    return preferredPath;
            }
        }

        var packageRoots = new[]
        {
            AppDomain.CurrentDomain.BaseDirectory,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages", "emgu.cv"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages", "emgu.cv.runtime.windows"),
        };

        foreach (var cascadeFileName in cascadeFileNames)
        {
            foreach (var packageRoot in packageRoots)
            {
                if (!Directory.Exists(packageRoot))
                    continue;

                var cascadeFilePath = Directory
                    .EnumerateFiles(packageRoot, cascadeFileName, SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (!string.IsNullOrEmpty(cascadeFilePath))
                    return cascadeFilePath;
            }
        }

        throw new FileNotFoundException($"顔認識用カスケードファイルが見つかりません: {string.Join(", ", cascadeFileNames)}");
    }

    private static string BuildFaceOutputFileNameBase(string rootFolderPath, string imageFilePath)
    {
        var relativePath = Path.GetRelativePath(rootFolderPath, imageFilePath);
        var baseName = Path.ChangeExtension(relativePath, null) ?? Path.GetFileNameWithoutExtension(imageFilePath);
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(baseName
            .Select(c => invalidChars.Contains(c) || c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar ? '_' : c)
            .ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "face" : sanitized;
    }

    private static bool IsSupportedImageFile(string imageFilePath)
    {
        var extension = Path.GetExtension(imageFilePath)?.ToLowerInvariant();
        return extension is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff";
    }
}
