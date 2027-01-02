using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using FehOcr.Common;
using SnippingToolOcr;

namespace FehOcr.CommonTest;

[TestClass]
public class ImageSourceTests
{
    private static readonly string s_sampleImagePath =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Resources/SampleImage2.jpg"));

    private string _directory = "";

    [TestInitialize]
    public void Initialize() => _directory = Path.Combine(Path.GetTempPath(), $"feh-image-test-{Guid.NewGuid():N}");

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [TestMethod]
    public void MemoryImage_IsReadableWithoutFile()
    {
        var image = new ImageSource("メモリ.png", CreatePng(40, 30));
        Assert.AreEqual(new Size(40, 30), image.GetSize());
        using (var bitmap = image.OpenBitmap())
            Assert.AreEqual(Color.Red.ToArgb(), bitmap.GetPixel(39, 29).ToArgb());
        Assert.IsFalse(File.Exists(image.Name));
    }

    [TestMethod]
    public void Save_CreatesDirectoryAndDoesNotOverwrite()
    {
        var image = new ImageSource("a-00-00-01-500.png", CreatePng(4, 3));
        image.Save(_directory);
        image.Save(_directory);
        CollectionAssert.AreEqual(new[] { "a-00-00-01-500-01.png", "a-00-00-01-500.png" },
            Directory.GetFiles(_directory).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
        ImageSource saved = Path.Combine(_directory, "a-00-00-01-500.png");
        CollectionAssert.AreEqual(image.ReadBytes(), saved.ReadBytes());
    }

    /// <summary>メモリ上の画像でも、ファイルから読む SnippingToolOcr の公開メソッドと同じ結果になる。</summary>
    [TestMethod]
    public void ConvertToText_MatchesFileBasedOcr()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "image.png");
        using (var bitmap = new Bitmap(s_sampleImagePath))
        {
            // 公開メソッドは解像度（DPI）の情報に合わせて画像を拡大・縮小してしまうので、等倍になる値にする
            bitmap.SetResolution(96, 96);
            bitmap.Save(path, ImageFormat.Png);
        }
        var ocr = new Ocr();
        var expected = ocr.ConvertToText(path).Select(Format).ToArray();
        Assert.IsNotEmpty(expected);
        CollectionAssert.AreEqual(expected, ocr.ConvertToText(new ImageSource("image.png", File.ReadAllBytes(path))).Select(Format).ToArray());

        static string Format(Line x) => $"{x.Text} {x.X1:0},{x.Y1:0} {x.X3:0},{x.Y3:0}";
    }

    /// <summary>96DPIでない画像でも、右端が切れずにすべて読める。</summary>
    [TestMethod]
    public void ConvertToText_IgnoresResolutionOfImage() =>
        Assert.Contains("滅びの剣", string.Concat(new Ocr().ConvertToText((ImageSource)s_sampleImagePath).Select(x => x.Text)));

    private static byte[] CreatePng(int width, int height)
    {
        using var bitmap = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.Clear(Color.Red);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
}
