using Microsoft.Data.Sqlite;
using SnippingToolOcr;
using System;
using System.Collections.Generic;
using System.IO;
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
    public static bool ExaminesIsSkillInfoImage(string imagePath)
    {
        var ocr = new Ocr();
        var lines = ocr.ConvertToText(imagePath);
        if (lines.Length < 3)
        {
            return false;
        }

        for (int i = 0; i < 3; ++i)
        {
            var line = lines[i];
            if (line.Text.StartsWith("習得可能スキル"))
            {
                return true;
            }
        }

        return false;
    }

    public static IList<SkillInfo> ExtractSKillInfos(string imagePath)
    {
        var svc = new OcrService();

        var adjustImagePath = Path.Combine(AppContext.BaseDirectory,
            Path.GetFileNameWithoutExtension(imagePath) + ".tmp" + Path.GetExtension(imagePath));
        svc.CreatePreprocessedImageForOcr(imagePath, adjustImagePath,
            40);

        var ocr = new Ocr();
        if (!ocr.IsAvailable)
            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

        var lines = ocr.ConvertToText(adjustImagePath);
        var messages = SkillInfoExtractor.ExtractSkillMessages(lines);
        var skillInfos = SkillInfoExtractor.ExtractSkillInfos(messages).ToList();

        // タイプは輝度をいじってない方が安定するので、もう一度OCRしてタイプだけ上書きする
        {
            var lines2 = ocr.ConvertToText(imagePath);
            var messages2 = SkillInfoExtractor.ExtractSkillMessages(lines2);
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

        foreach (var skillInfo in skillInfos)
        {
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

    public static List<ExtractedMessage> ExtractSkillMessages(IEnumerable<Line> lines)
    {
        var messages = new List<ExtractedMessage>();
        var message = new ExtractedMessage();
        messages.Add(message);
        foreach (var line in lines)
        {
            //Console.WriteLine($"pos=({line.X1}, {line.Y1}), height={line.Y3 - line.Y1}: {line.Text}");
            if (message.IsPartOfMessage(line))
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

    private static bool EndsWithNumber(this string text)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        char lastChar = text[^1];
        return char.IsDigit(lastChar);
    }

    private static readonly HashSet<string> s_PassivePrefix = new HashSet<string>
    {
        "C", "※", "◎", "ご", "F"
    };
    private static string[] s_SpecialPrefix =
    {
        "多", "ご", "巴", "&", "ら"
    };

    public static List<SkillInfo> ExtractSkillInfos(List<ExtractedMessage> messages)
    {
        var result = new List<SkillInfo>();
        SkillInfo skillInfo = new();
        foreach (var message in messages)
        {
            var text = message.ToString();
            if (text.StartsWith("習得可能"))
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
            else if (
                text.EndsWithNumber() &&
                (
                text.StartsWith("@") ||
                text.StartsWith("33") ||
                text.StartsWith("3") ||
                text.StartsWith("G")
                ))
            {
                // 奥義カウント
                var specialCountText = text.Replace("@", "").Replace("33", "").Replace("G", "").Trim();
                if (specialCountText.Length == 2 && specialCountText.StartsWith("3"))
                {
                    specialCountText = specialCountText.Substring(1);
                }

                if (int.TryParse(specialCountText, out var specialCount))
                {
                    skillInfo = skillInfo with
                    {
                        count = specialCount,
                        type = "奥義"
                    };
                }
                continue;
            }
            else if (text.StartsWith("A"))
            {
                skillInfo = skillInfo with
                {
                    name = text.Substring(1).Trim(),
                    type = "パッシブA"
                };
                continue;
            }
            else if (s_PassivePrefix.Any(x => text.StartsWith(x + "A")))
            {
                skillInfo = skillInfo with
                {
                    name = text.Substring(2).Trim(),
                    type = "パッシブA"
                };
                continue;
            }
            else if (text.StartsWith("B"))
            {
                skillInfo = skillInfo with
                {
                    name = text.Substring(1).Trim(),
                    type = "パッシブB"
                };
                continue;
            }
            else if (s_PassivePrefix.Any(x => text.StartsWith(x + "B")))
            {
                skillInfo = skillInfo with
                {
                    name = text.Substring(2).Trim(),
                    type = "パッシブB"
                };
                continue;
            }
            else if (text.StartsWith("C") || text.StartsWith("c"))
            {
                skillInfo = skillInfo with
                {
                    name = text.Substring(1).Trim(),
                    type = "パッシブC"
                };
                continue;
            }
            else if (s_PassivePrefix.Any(x => text.StartsWith(x + "C") || text.StartsWith(x + "c")))
            {
                skillInfo = skillInfo with
                {
                    name = text.Substring(2).Trim(),
                    type = "パッシブC"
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
