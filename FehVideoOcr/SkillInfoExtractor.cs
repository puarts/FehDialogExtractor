using Microsoft.Data.Sqlite;
using SnippingToolOcr;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media.Media3D;

namespace FehDialogExtractor.Sevices;

public record SkillInfo(
    string name = "",
    string description = "",
    string type = "",
    int count = -1,
    int might = -1);

public static class SkillInfoExtractor
{
    internal const string SkillListTitle = "習得可能スキル";

    // 画面をキャプチャした画像の高さの目安。行をまとめるしきい値はこの大きさで調整している
    private const float StandardImageHeight = 1000;

    // 動画から直接取り出した画像は大きく、暗い背景の文字まで読めてしまうので、より明るいところまで黒くする
    private const int DarkPixelThreshold = 40;
    private const int LargeImageDarkPixelThreshold = 80;

    public static bool ExaminesIsSkillInfoImage(string imagePath)
    {
        var ocr = new Ocr();
        return IsSkillInfoImage(ocr.ConvertToText(imagePath));
    }

    internal static bool IsSkillInfoImage(IReadOnlyList<Line> lines) =>
        lines.Count >= 3 && lines.Take(3).Any(x => x.Text.Contains(SkillListTitle));

    public static IList<SkillInfo> ExtractSKillInfos(string imagePath)
    {
        var svc = new OcrService();

        var adjustImagePath = Path.Combine(AppContext.BaseDirectory,
            Path.GetFileNameWithoutExtension(imagePath) + ".tmp" + Path.GetExtension(imagePath));
        var scale = GetImageScale(imagePath);
        svc.CreatePreprocessedImageForOcr(imagePath, adjustImagePath,
            scale > 1 ? LargeImageDarkPixelThreshold : DarkPixelThreshold);

        var ocr = new Ocr();
        if (!ocr.IsAvailable)
            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

        var lines = ocr.ConvertToText(adjustImagePath);
        var messages = SkillInfoExtractor.ExtractSkillMessages(lines, scale);
        var skillInfos = SkillInfoExtractor.ExtractSkillInfos(messages).ToList();

        // タイプは輝度をいじってない方が安定するので、もう一度OCRしてタイプだけ上書きする
        {
            var lines2 = ocr.ConvertToText(imagePath);
            var messages2 = SkillInfoExtractor.ExtractSkillMessages(lines2, scale);
            var skillInfos2 = SkillInfoExtractor.ExtractSkillInfos(messages2);

            for (int i = 0; i < skillInfos.Count; ++i)
            {
                var skillInfo = skillInfos[i];
                var skillInfo2 = skillInfos2.FirstOrDefault(x => x.name == skillInfo.name);
                if (skillInfo2 is null)
                {
                    continue;
                }

                if (skillInfo.type == "")
                {
                    skillInfos[i] = skillInfos[i] with
                    {
                        type = skillInfo2.type,
                    };
                }
                if (skillInfos[i].type == "奥義" && skillInfo2.count > 0)
                {
                    skillInfos[i] = skillInfos[i] with
                    {
                        count = skillInfo2.count,
                    };

                }
            }

            LogSkillInfos(lines, messages, skillInfos);
            LogSkillInfos(lines2, messages2, skillInfos2);
        }
        return skillInfos;
    }

    /// <summary>説明文の行を、DBに登録する形式につなげる。</summary>
    internal static string GetDescription(IReadOnlyList<Line> lines, string imagePath) => lines.Count == 0 ? "" : string.Join("<br>",
        ExtractSkillMessages(lines, GetImageScale(imagePath)).Select(x => x.ToString().Replace(" ", "").Replace(Environment.NewLine, "<br>")));

    private static void LogSkillInfos(IEnumerable<Line> lines2, IEnumerable<ExtractedMessage> messages2, IEnumerable<SkillInfo> skillInfos2)
    {
        {
            foreach (var line in lines2)
            {
                Console.WriteLine($"({line.X1}, {line.Y1})({line.X3}, {line.Y3}): {line.Text}");
            }

            Console.WriteLine("======================");
            Console.WriteLine("======================");
            foreach (var message in messages2)
            {
                Console.WriteLine(message.ToString());
                Console.WriteLine();
            }
            Console.WriteLine("======================");
            Console.WriteLine("======================");
            foreach (var skillInfo in skillInfos2)
            {
                Console.WriteLine($"Name: {skillInfo.name}");
                Console.WriteLine($"Description: {skillInfo.description}");
                Console.WriteLine($"Type: {skillInfo.type}");
                Console.WriteLine($"SpecialCount: {skillInfo.count}");
                Console.WriteLine($"Might: {skillInfo.might}");
                Console.WriteLine();
            }
        }
    }

    public static void AddSkillRowsToSqlite3Db(IEnumerable<SkillInfo> skillInfos, string dbPath)
    {
        string tableName = "skills";

        using var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();

        foreach (var extracted in skillInfos)
        {
            var skillInfo = extracted with { name = FehVideoOcr.SkillName.Normalize(extracted.name) };
            // 既に同名のスキルが存在するか確認
            var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = $"SELECT COUNT(*) FROM {tableName} WHERE name = @name";
            checkCommand.Parameters.AddWithValue("@name", skillInfo.name ?? (object)DBNull.Value);
            var count = (long?)checkCommand.ExecuteScalar() ?? 0;

            if (count > 0)
            {
                // 既に存在する場合はスキップ
                continue;
            }

            var command = connection.CreateCommand();
            command.CommandText = $@"
                INSERT INTO {tableName} (name, description, type, count, might)
                VALUES (@name, @description, @type, @count, @might)
            ";

            command.Parameters.AddWithValue("@name", skillInfo.name ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@description", skillInfo.description ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@type", skillInfo.type ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@count", skillInfo.count == -1 ? (object)DBNull.Value : skillInfo.count);
            command.Parameters.AddWithValue("@might", skillInfo.might == -1 ? (object)DBNull.Value : skillInfo.might);

            command.ExecuteNonQuery();
        }
    }

    /// <returns>標準より大きい画像の拡大率。標準に近い画像は 1。</returns>
    private static float GetImageScale(string imagePath)
    {
        using var stream = File.OpenRead(imagePath);
        using var image = System.Drawing.Image.FromStream(stream, false, false);
        var scale = image.Height / StandardImageHeight;
        return scale < 1.2f ? 1 : scale;
    }

    public static List<ExtractedMessage> ExtractSkillMessages(IEnumerable<Line> lines, float scale = 1)
    {
        var messages = new List<ExtractedMessage>();
        var message = new ExtractedMessage();
        messages.Add(message);
        foreach (var line in lines)
        {
            //Console.WriteLine($"pos=({line.X1}, {line.Y1}), height={line.Y3 - line.Y1}: {line.Text}");
            if (message.IsPartOfMessage(line, scale))
            {
                message.Lines.Add(line);
            }
            else
            {
                message = new ExtractedMessage();
                message.Lines.Add(line);
                messages.Add(message);
            }
        }
        return messages;
    }

    // パッシブ種別の A/B/C。手前のアイコンが "エ" "M" "餐" などの文字として認識されることがある
    private static readonly Regex s_PassiveNameRegex = new(
        @"^(?<icon>[A-Za-z]|[^A-Za-z\s]{1,2})??(?<slot>[ABCc])(?![A-Za-z:])(?<name>.*)$",
        RegexOptions.Singleline);

    // 奥義カウント。アイコンが "@" "G" "C" "e" などの文字として認識されることがある
    private static readonly Regex s_SpecialCountRegex = new(@"^(?:@|33|[23]|[GCe])\s*(?<count>\d)$");

    private static readonly string[] s_SpecialPrefix =
    {
        "多", "ご", "巴", "&", "ら", "3", "'"
    };

    public static List<SkillInfo> ExtractSkillInfos(List<ExtractedMessage> messages)
    {
        var result = new List<SkillInfo>();
        SkillInfo skillInfo = new();
        foreach (var message in messages)
        {
            var text = message.ToString();
            if (text.StartsWith("習得可能") || text.Contains(SkillListTitle))
            {
                continue;
            }
            int descriptionCharCountThreshold = 15; // 説明の文字数の閾値を設定

            var isOneLine = message.Lines.Count == 1;
            if (text.StartsWith("紋章士効果"))
            {
                break;
            }

            if (text.StartsWith("威力:"))
            {
                var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string mightText = "";
                if (parts.Length == 1)
                {
                    mightText = text.Replace("威力:", "").Trim();
                }
                else
                {
                    mightText = parts[0].Replace("威力:", "").Trim();
                }

                if (int.TryParse(mightText, out var might))
                {
                    skillInfo = skillInfo with
                    {
                        might = might,
                        type = "武器",
                    };
                }

                var lines = text.Split(Environment.NewLine);
                if (lines.Length == 1)
                {
                    continue;
                }

                // 説明文と繋がってしまったケースは2行目以降を説明文として扱う
                text = string.Join(Environment.NewLine, lines.Skip(1));
            }
            else if (text.StartsWith("射程:"))
            {
                if (skillInfo.might == -1)
                {
                    // 射程だけの場合はサポートスキルとして扱う
                    skillInfo = skillInfo with
                    {
                        type = "サポート",
                    };
                }
                var lines = text.Split(Environment.NewLine);
                if (lines.Length == 1)
                {
                    // 射程情報は無視する
                    continue;
                }

                // 射程と説明文が同じ文章にある場合、2行目以降を説明文として扱う
                text = string.Join(Environment.NewLine, lines.Skip(1));
            }
            else if (s_SpecialCountRegex.Match(text) is { Success: true } countMatch)
            {
                skillInfo = skillInfo with
                {
                    count = int.Parse(countMatch.Groups["count"].Value),
                    type = "奥義"
                };
                continue;
            }
            else if (s_PassiveNameRegex.Match(text) is { Success: true } passiveMatch
                && (isOneLine || !passiveMatch.Groups["icon"].Success))
            {
                skillInfo = skillInfo with
                {
                    name = passiveMatch.Groups["name"].Value.Trim(),
                    type = "パッシブ" + passiveMatch.Groups["slot"].Value.ToUpperInvariant()
                };
                continue;
            }
            else
            {
                if (skillInfo.name != "")
                {
                    // 既にスキル名が設定されている場合、数値なら奥義カウントとして扱う
                    if (text.Trim().Length == 1 && char.IsDigit(text[0]))
                    {
                        skillInfo = skillInfo with
                        {
                            count = int.Parse(text.Trim()),
                            type = "奥義"
                        };
                        continue;
                    }
                }
                else if (isOneLine && text.Length > 1)
                {
                    // 1行の説明文をスキル名として扱う
                    skillInfo = skillInfo with { name = text.Trim() };
                    continue;
                }
            }

            if (skillInfo.name != "")
            {
                if (text.Length > descriptionCharCountThreshold)
                {

                    if (s_SpecialPrefix.Any(x => skillInfo.name.StartsWith(x)))
                    {
                        // 奥義アイコンが「多」や「ご」と認識されるケースがあるので、
                        // スキル名の先頭の「多」や「ご」を削除する
                        // 本当に「多」や「ご」から始まるスキル名は存在しないので、今のところ問題ない
                        skillInfo = skillInfo with
                        {
                            name = skillInfo.name.Substring(1).Trim(),
                            type = "奥義"
                        };
                    }

                    // 複数行を説明文としておく
                    result.Add(skillInfo with
                    {
                        description = text.Replace(" ", "").Replace(Environment.NewLine, "<br>")
                    });
                    skillInfo = new SkillInfo();
                }
                else
                {
                    Console.WriteLine($"skipped. \"{text}\"");
                }
            }
        }
        return result;
    }
}
