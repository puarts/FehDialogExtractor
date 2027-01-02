using System.Drawing;
using System.IO;

namespace FehOcr.Common;

/// <summary>読み取る画像。フォルダの画像はファイルから読み込み、動画から取り出した画像はストレージに書かずにメモリ上に持つ。</summary>
public sealed class ImageSource
{
    private readonly byte[]? _bytes;

    /// <param name="name">ファイル名にあたる名前（拡張子を含む）</param>
    /// <param name="bytes">PNGなどの形式の画像データ</param>
    public ImageSource(string name, byte[] bytes) => (Name, _bytes) = (name, bytes);

    private ImageSource(string path) => Name = path;

    /// <summary>ファイルの場合はパス、メモリ上の画像の場合は保存するときのファイル名。</summary>
    public string Name { get; }

    public static implicit operator ImageSource(string path) => new(path);

    public byte[] ReadBytes() => _bytes ?? File.ReadAllBytes(Name);

    // Bitmap は破棄されるまで元のストリームを使うため、ここでは閉じない
    public Bitmap OpenBitmap() => new(new MemoryStream(ReadBytes()));

    /// <summary>画素を展開せずに大きさだけを調べる。</summary>
    public Size GetSize()
    {
        using var stream = new MemoryStream(ReadBytes());
        using var image = Image.FromStream(stream, false, false);
        return image.Size;
    }

    /// <summary>画像をフォルダに保存する。同じ名前のファイルがある場合は番号を付ける。</summary>
    public void Save(string directory)
    {
        Directory.CreateDirectory(directory);
        var name = Path.GetFileNameWithoutExtension(Name);
        var extension = Path.GetExtension(Name);
        var path = Path.Combine(directory, name + extension);
        var suffix = 1;
        while (File.Exists(path))
            path = Path.Combine(directory, $"{name}-{suffix++:00}{extension}");
        File.WriteAllBytes(path, ReadBytes());
    }
}
