using SnippingToolOcr;
using System.Text;

namespace FehDialogExtractor.Sevices;

public record ExtractedMessage
{
    public List<Line> Lines { get; } = new List<Line>();

    private static List<StringConversionInfo> DescriptionTextConversionInfos { get; } = [
            new("增幅", "増幅"),
            new("擊", "撃"),
            new("－", "-"),
            new("~", "～"),
            new("備ー", "備-"),
            new("擊ー", "撃-"),
            new("さー", "さ-"),
            new("防ー", "防-"),
            new("備ー", "備-"),
            new("Pー", "P-"),
            new("ダメージー", "ダメージ-"),
            new("カウントー", "カウント-"),
            new("量ー", "量-"),
            new("量一", "量-"),
            new("＋", "+"),
            new("x", "×"),
            new("（", "("),
            new("）", ")"),
            new("奥盖", "奥義"),
            new("値", "値"),
            new(",", "、"),
            new(".", "、"),
            new("天顔", "天脈"),
            new("最大倍", "最大値"),
            new("自身の奥義発動カウント変動量を無効", "自身の奥義発動カウント変動量-を無効"),
            new("ダメージを%軽減","ダメージを○○%軽減"),
            new("ダメージ+×", "ダメージ+○×"),
            new("〇", "○"),
            new("+O(", "+○("),
            new("(Cは、", "(○は、"),
            new("·", "・")
    ];
    public static Dictionary<string, string> ContinuousLineEndStrings { get; } = new Dictionary<string, string>
    {
        {"、", "、"},
        {"かつ", "、"},
        {"で", ""},
        {"の", ""},
        {"が", "、"},
        {"を", "、"},
        {"。", "、"},
        {"は", "、"},
        {"や", "、"},
        {"に", "、"},
        {"と", "、"},
        {"か", "、"},
        {"うち", "、"},
        {"場合", "、"},
        {"による", ""},
        {"されている", ""},
        {"にいる", ""},
    };

    public static Dictionary<string, bool> ContinuousLineTopStrings { get; } = new Dictionary<string, bool>
    {
        {"(", false},
        {"だけ", false},
        {"味方:", true},
        {"条件B:", true },
        {"条件C:", true },
        {"同系統効果複数時", true },
    };
    public static HashSet<string> DiscontinuousLineTopStrings { get; } = new HashSet<string>
    {
        "(このスキルによる",
        "(以下の効果は"
    };

    private float CalcAverateX1()
    {
        return Lines.Sum(x => (int)x.X1) / (float)Lines.Count;
    }
    private float GetMinX1()
    {
        return Lines.Min(x => (int)x.X1);
    }
    private float CalcAverateY1()
    {
        return Lines.Sum(x => (int)x.Y1) / (float)Lines.Count;
    }
    private float GetMaxY1()
    {
        return Lines.Max(x => (int)x.Y1);
    }

    private float CalcAverageFontHeight()
    {
        if (Lines.Count == 0) return 0;
        return Lines.Sum(x => GetFontHeight(x)) / Lines.Count;
    }

    private static float GetFontHeight(Line line)
    {
        return line.Y3 - line.Y1;
    }

    /// <param name="scale">画像の拡大率。ピクセル単位のしきい値に掛ける。</param>
    public bool IsPartOfMessage(Line line, float scale = 1)
    {
        var fontHeight = CalcAverageFontHeight();
        if (fontHeight == 0) return true;

        // フォントの大きさ比較
        {
            var otherFontHeight = GetFontHeight(line);
            var fontHeightDiff = Math.Abs(fontHeight - otherFontHeight);
            var fontHeightThreshold = 3 * scale;
            if (fontHeightDiff > fontHeightThreshold) return false;
        }

        {
            var lineHeightThreshold = fontHeight + fontHeight * 0.7f;
            var maxY1 = Lines.Max(x => x.Y1);
            var yMaxThershold = maxY1 + lineHeightThreshold;
            var yMinThreshold = maxY1 + fontHeight;
            //if (!(yMinThreshold < line.Y1 && line.Y1 < yMaxThershold)) return false;
        }

        // 同じ行の判定
        {
            var maxY1 = GetMaxY1();
            var topThreshold = 3 * scale;
            var bottomThreshold = 3 * scale;
            bool isSameLine = maxY1 - topThreshold < line.Y1 && line.Y1 < maxY1 + bottomThreshold;
            if (isSameLine)
            {
                // 同じ行で、位置が離れてる場合は、別のメッセージとして扱う
                return false;
            }
        }

        // 左右の位置比較
        {
            var minX1 = GetMinX1();
            var leftThreshold = fontHeight * 0.3f;
            var rightThreshold = fontHeight * 15; // (の次の行にマージンが入るケースがあるので数文字分許容
            return minX1 - leftThreshold < line.X1 && line.X1 < minX1 + rightThreshold;
            //return Math.Abs(minX1 - line.X1) < matchPixelThreshold;
        }
    }

    public override string ToString()
    {
        StringBuilder result = new();
        int lineCount = Lines.Count;
        int lineIndex = 0;
        foreach (var line in Lines)
        {
            var text = ReplaceDescription(line.Text.Trim());
            if (result.Length > 0)
            {
                var key = ContinuousLineTopStrings.Keys.FirstOrDefault(x => text.StartsWith(x));
                if (key != null && !DiscontinuousLineTopStrings.Any(text.StartsWith))
                {
                    var addsComma = ContinuousLineTopStrings[key];
                    // 前の行の改行を削除して、連続する行として扱う
                    if (result[^1] == '\n')
                    {
                        var lineBreakLength = Environment.NewLine.Length;
                        _ = result.Remove(result.Length - lineBreakLength, lineBreakLength);
                        if (addsComma)
                        {
                            result.Insert(result.Length, "、");
                        }
                    }
                }
            }

            if (lineIndex == lineCount - 1)
            {
                _ = result.Append(text);
                break;
            }

            {
                var key = ContinuousLineEndStrings.Keys.OrderBy(x => x.Length).FirstOrDefault(x => text.EndsWith(x));
                if (key != null)
                {
                    var endOfLine = ContinuousLineEndStrings[key];
                    // Do something if the last character is in the set
                    if (text.EndsWith("、") || text.EndsWith("。"))
                    {
                        _ = result.Append(text);
                    }
                    else
                    {
                        _ = result.Append(text + endOfLine);
                    }
                }
                else
                {
                    _ = result.AppendLine(text);
                }
            }
            ++lineIndex;
        }
        return result.ToString();
    }
    private static string ReplaceDescription(string text)
    {
        foreach (var info in DescriptionTextConversionInfos)
        {
            text = text.Replace(info.Source, info.Destination);
        }
        return text;
    }
}
