using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace FehDialogExtractor.Sevices;

public static class FeShadowsHtmlToDatabaseImporter
{
    public static void HtmlToDatabase(string databasePath, IEnumerable<string> topicUrls)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();

        var discipleColumns = GetTableColumns(connection, "disciples");
        var magicColumns = GetTableColumns(connection, "magics");

        using var client = new HttpClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "ja-JP,ja;q=0.9,en-US;q=0.8");

        foreach (var topicUrl in topicUrls)
        {
            var html = DownloadTopicHtml(client, topicUrl);
            ImportTopicHtml(connection, discipleColumns, magicColumns, html, topicUrl);
        }
    }

    internal static void ImportTopicHtml(SqliteConnection connection, string html, string topicUrl)
    {
        ImportTopicHtml(connection, GetTableColumns(connection, "disciples"), GetTableColumns(connection, "magics"), html, topicUrl);
    }

    private static void ImportTopicHtml(SqliteConnection connection, List<string> discipleColumns, List<string> magicColumns, string html, string topicUrl)
    {
        var plainText = HtmlToPlainText(html);
        var disciple = ParseDisciple(plainText, html, topicUrl)
            ?? throw new InvalidOperationException($"使徒を抽出できませんでした: {topicUrl}");
        var magics = ParseMagics(plainText, disciple.Name);

        InsertDiscipleIfNotExists(connection, discipleColumns, disciple, magics);
        foreach (var magic in magics)
        {
            InsertMagicIfNotExists(connection, magicColumns, magic, disciple);
        }
    }

    private static string DownloadTopicHtml(HttpClient client, string topicUrl)
    {
        var candidates = new List<string> { topicUrl };

        if (topicUrl.EndsWith("/", StringComparison.Ordinal))
        {
            candidates.Add(topicUrl + "index.html");
        }
        else if (!topicUrl.EndsWith("index.html", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(topicUrl + "/index.html");
        }

        HttpRequestException? lastError = null;
        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                return client.GetStringAsync(candidate).GetAwaiter().GetResult();
            }
            catch (HttpRequestException exception)
            {
                lastError = exception;
            }
        }

        throw new HttpRequestException($"ページを取得できませんでした: {topicUrl}", lastError);
    }

    private static string HtmlToPlainText(string html)
    {
        var withoutScript = Regex.Replace(html, "<script[\\s\\S]*?</script>", " ", RegexOptions.IgnoreCase);
        var withoutStyle = Regex.Replace(withoutScript, "<style[\\s\\S]*?</style>", " ", RegexOptions.IgnoreCase);
        var withoutTags = Regex.Replace(withoutStyle, "<[^>]+>", " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        return Regex.Replace(decoded, "\\s+", " ").Trim();
    }

    private static DiscipleInfo? ParseDisciple(string text, string html, string sourceUrl)
    {
        var fullNameMatch = Regex.Match(text, "使徒[「\"](?<full>[^」\"]+)[」\"]");
        var fullName = fullNameMatch.Success
            ? fullNameMatch.Groups["full"].Value.Trim()
            : FindDiscipleHeading(html, text);
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return null;
        }

        var name = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? fullName;

        string? title = null;
        var titleTokens = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (titleTokens.Length >= 2)
        {
            title = string.Join(' ', titleTokens.Take(titleTokens.Length - 1));
        }

        var releaseDate = ParseReleaseDate(text);
        var howToGet = ParseHowToGet(text);

        var weaponMatch = Regex.Match(text, "属性・武器：(?<weapon>[^（\\s]+)");
        var colorMatch = Regex.Match(text, "（\\s*(?<color>赤|青|緑|無)\\s*属性\\s*）");
        var typeMatch = Regex.Match(text, "タイプ：(?<type>[^\\s]+)");
        var lightStatusMatch = Regex.Match(text, "光\\s*HP：(?<lhp>\\d+)\\s*攻撃：(?<latk>\\d+)");
        var darkStatusMatch = Regex.Match(text, "闇\\s*HP：(?<dhp>\\d+)\\s*攻撃：(?<datk>\\d+)");

        return new DiscipleInfo(
            Name: name,
            FullName: fullName,
            Title: title,
            Weapon: weaponMatch.Success ? NormalizeWeaponType(weaponMatch.Groups["weapon"].Value.Trim()) : null,
            AttributeColor: colorMatch.Success ? colorMatch.Groups["color"].Value.Trim() : null,
            Type: typeMatch.Success ? NormalizeDiscipleClass(typeMatch.Groups["type"].Value) : null,
            LightHp: ParseNullableInt(lightStatusMatch, "lhp"),
            LightAttack: ParseNullableInt(lightStatusMatch, "latk"),
            DarkHp: ParseNullableInt(darkStatusMatch, "dhp"),
            DarkAttack: ParseNullableInt(darkStatusMatch, "datk"),
            ReleaseDate: releaseDate,
            HowToGet: howToGet,
            SourceUrl: sourceUrl);
    }

    private static string? FindDiscipleHeading(string html, string text)
    {
        var matches = Regex.Matches(
            html,
            "<h3\\b[^>]*>(?<heading>[\\s\\S]*?)</h3\\s*>(?:(?!<h[1-6]\\b)[\\s\\S])*?属性・武器：",
            RegexOptions.IgnoreCase);

        foreach (Match match in matches)
        {
            var heading = HtmlToPlainText(match.Groups["heading"].Value);
            if (heading.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2 &&
                Regex.IsMatch(text, $"[「\"]\\s*{Regex.Escape(heading)}\\s*[」\"]"))
            {
                return heading;
            }
        }

        return null;
    }

    private static List<MagicInfo> ParseMagics(string text, string? ownerName)
    {
        var list = new List<MagicInfo>();
        const string formMarker = "【\\s*(?<form>光|闇)の姿で使用\\s*】\\s*";
        const string body = "効果：(?<effect>.+?)(?:\\s*範囲：(?<range>.+?))?\\s*次の魔法使用までの時間：(?<cooldown>[^\\s]+(?:（[^）]+）)?)";
        var matches = Regex.Matches(
            text,
            $"[「\"](?<name>[^」\"]+)[」\"]\\s*(?:{formMarker})?{body}",
            RegexOptions.Singleline);
        // 同じ魔法の別形態は名前を持たず、直前の形態（と注釈）の直後に続く
        var nextFormRegex = new Regex(
            $"\\G\\s*(?:※[^【「]*)?{formMarker}{body}",
            RegexOptions.Singleline);

        foreach (Match match in matches)
        {
            var name = NormalizeDiscipleMagicName(match.Groups["name"].Value.Trim());
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var magic = CreateMagicInfo(name, match, ownerName);
            var nextForm = magic.Form is null ? Match.Empty : nextFormRegex.Match(text, match.Index + match.Length);
            if (nextForm.Success)
            {
                magic = magic with { AlternateForm = CreateMagicInfo(name, nextForm, ownerName) };
            }

            list.Add(magic);
        }

        return list;
    }

    private static MagicInfo CreateMagicInfo(string name, Match match, string? ownerName)
    {
        return new MagicInfo(
            Name: name,
            Effect: match.Groups["effect"].Value.Trim(),
            Range: match.Groups["range"].Success ? match.Groups["range"].Value.Trim() : string.Empty,
            CooldownText: match.Groups["cooldown"].Value.Trim(),
            OwnerName: ownerName,
            Form: match.Groups["form"].Success ? match.Groups["form"].Value : null);
    }

    private static int? ParseNullableInt(Match match, string groupName)
    {
        if (!match.Success)
        {
            return null;
        }

        return int.TryParse(match.Groups[groupName].Value, out var value) ? value : null;
    }

    private static string? ParseReleaseDate(string text)
    {
        var match = Regex.Match(text, "(?<y>\\d{4})/(?<m>\\d{1,2})/(?<d>\\d{1,2})");
        if (!match.Success)
        {
            return null;
        }

        var y = match.Groups["y"].Value;
        var m = match.Groups["m"].Value.PadLeft(2, '0');
        var d = match.Groups["d"].Value.PadLeft(2, '0');
        return $"{y}-{m}-{d}";
    }

    private static string? ParseHowToGet(string text)
    {
        if (text.Contains("シーズンパス", StringComparison.Ordinal))
        {
            return "シーズンパス";
        }

        if (Regex.IsMatch(text, "第\\d+部"))
        {
            return "物語";
        }

        return null;
    }

    private static List<string> GetTableColumns(SqliteConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName})";

        using var reader = command.ExecuteReader();
        var columns = new List<string>();

        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private static string? FindFirstExistingColumn(IEnumerable<string> columns, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var hit = columns.FirstOrDefault(x => string.Equals(x, candidate, StringComparison.OrdinalIgnoreCase));
            if (hit is not null)
            {
                return hit;
            }
        }

        return null;
    }

    private static void InsertDiscipleIfNotExists(
        SqliteConnection connection,
        List<string> columns,
        DiscipleInfo disciple,
        IReadOnlyList<MagicInfo> magics)
    {
        var values = new Dictionary<string, object?>();
        AddValueIfColumnExists(values, columns, disciple.Name, "name");
        AddValueIfColumnExists(values, columns, disciple.Title, "epithet");
        AddValueIfColumnExists(values, columns, disciple.Type, "class");
        AddValueIfColumnExists(values, columns, disciple.AttributeColor, "color");
        AddValueIfColumnExists(values, columns, disciple.Weapon, "weapon_type");
        AddValueIfColumnExists(values, columns, FormatDiscipleMagics(magics), "magics");
        AddValueIfColumnExists(values, columns, disciple.ReleaseDate, "release_date");
        AddValueIfColumnExists(values, columns, disciple.HowToGet, "how_to_get");
        AddValueIfColumnExists(values, columns, disciple.LightHp, "hp_lv1");
        AddValueIfColumnExists(values, columns, disciple.LightAttack, "atk_lv1");
        AddValueIfColumnExists(values, columns, disciple.DarkHp, "hp_shadow_lv1");

        if (values.Count == 0)
        {
            return;
        }

        var keysForCheck = new List<string>();
        AddUniqueKeyIfExists(keysForCheck, values, "name");

        if (keysForCheck.Count == 0)
        {
            InsertRow(connection, "disciples", values);
            return;
        }

        if (!RowExists(connection, "disciples", values, keysForCheck))
        {
            InsertRow(connection, "disciples", values);
        }
    }

    private static void InsertMagicIfNotExists(SqliteConnection connection, List<string> columns, MagicInfo magic, DiscipleInfo? disciple)
    {
        var values = new Dictionary<string, object?>();
        AddValueIfColumnExists(values, columns, magic.Name, "name");
        AddValueIfColumnExists(values, columns, BuildMagicDescription(magic), "description");
        AddValueIfColumnExists(values, columns, ParseMagicType(magic.Name), "type");
        AddValueIfColumnExists(values, columns, ParseMagicColor(magic.Effect), "color");
        AddValueIfColumnExists(values, columns, NormalizeCoolTime(magic.CooldownText), "cool_time");
        AddValueIfColumnExists(values, columns, ParseUseLimit(magic.Effect, magic.CooldownText), "use_limit");
        AddValueIfColumnExists(values, columns, disciple?.ReleaseDate, "release_date");
        AddValueIfColumnExists(values, columns, ParseExclusiveTo(magic), "exclusive_to");

        if (values.Count == 0)
        {
            return;
        }

        var keysForCheck = new List<string>();
        AddUniqueKeyIfExists(keysForCheck, values, "name");
        AddUniqueKeyIfExists(keysForCheck, values, "exclusive_to");

        if (keysForCheck.Count == 0)
        {
            InsertRow(connection, "magics", values);
            return;
        }

        if (!RowExists(connection, "magics", values, keysForCheck))
        {
            InsertRow(connection, "magics", values);
        }
    }

    private static string NormalizeDiscipleClass(string rawType)
    {
        return rawType.Trim().Replace("タイプ", string.Empty, StringComparison.Ordinal);
    }

    private static string NormalizeWeaponType(string rawWeapon)
    {
        if (rawWeapon.StartsWith("竜石", StringComparison.Ordinal))
        {
            return "竜";
        }

        return rawWeapon;
    }

    private static string FormatDiscipleMagics(IReadOnlyList<MagicInfo> magics)
    {
        if (magics.Count == 0)
        {
            return string.Empty;
        }

        return "|" + string.Join("|", magics.Select(x => NormalizeDiscipleMagicName(x.Name))) + "|";
    }

    private static string NormalizeDiscipleMagicName(string name)
    {
        return name.Replace('（', '(').Replace('）', ')');
    }

    private static string BuildMagicDescription(MagicInfo magic)
    {
        var effect = FormatMagicEffect(magic.Effect);
        var description = string.IsNullOrWhiteSpace(magic.Range)
            ? $"{effect}\n次の魔法使用までの時間：{magic.CooldownText}"
            : $"{effect}\n範囲：{magic.Range}\n次の魔法使用までの時間：{magic.CooldownText}";

        if (magic.Form is not null)
        {
            description = $"【{magic.Form}の姿で使用】\n{description}";
        }

        return magic.AlternateForm is null
            ? description
            : $"{description}\n\n{BuildMagicDescription(magic.AlternateForm)}";
    }

    private static string FormatMagicEffect(string effect)
    {
        var formatted = effect.Trim();
        formatted = Regex.Replace(formatted, "【HP(?<hp>\\d+)、攻撃(?<atk>\\d+)】", "HP【${hp}】、攻撃【${atk}】");
        formatted = Regex.Replace(formatted, "(?<!【)(\\d+)(?=ダメージ|回復)", "【$1】");
        formatted = Regex.Replace(formatted, "(?<!【)(\\d+)(?=%)", "【$1】");
        formatted = Regex.Replace(formatted, "(?<=HP)(\\d+)", "【$1】");
        formatted = Regex.Replace(formatted, "(?<=攻撃)(\\d+)", "【$1】");
        formatted = Regex.Replace(
            formatted,
            "\\s+(?=(自分のマスに、|自分に、|自分に受ける|自分と、|[^\\s]+には|対象と、|攻撃力|HP【))",
            "\n");
        formatted = formatted.Replace("自分のマスに、受ける攻撃ダメージ-【25】%＜永続＞", "自分のマスに、受ける攻撃ダメージ-25%＜永続＞", StringComparison.Ordinal);
        return formatted;
    }

    private static string ParseExclusiveTo(MagicInfo magic)
    {
        if (magic.Name.Contains("耐久専用", StringComparison.Ordinal))
        {
            return "|耐久|";
        }

        if (magic.Name.Contains("攻撃専用", StringComparison.Ordinal))
        {
            return "|攻撃|";
        }

        if (magic.Name.Contains("飛行専用", StringComparison.Ordinal))
        {
            return "|飛行|";
        }

        if (magic.Name.Contains("騎馬専用", StringComparison.Ordinal))
        {
            return "|騎馬|";
        }

        if (magic.Name.Contains("書専用", StringComparison.Ordinal))
        {
            return "|書|";
        }

        if (magic.Name.Contains("竜石", StringComparison.Ordinal))
        {
            return "|竜|";
        }

        return string.Empty;
    }

    private static string ParseMagicType(string magicName)
    {
        if (magicName.EndsWith("EX", StringComparison.OrdinalIgnoreCase))
        {
            return "専用";
        }

        if (magicName.StartsWith("ダーク", StringComparison.Ordinal))
        {
            return "闇";
        }

        return "光";
    }

    private static string? ParseMagicColor(string effect)
    {
        var match = Regex.Match(effect, "（(?<color>赤|青|緑|無)）");
        return match.Success ? match.Groups["color"].Value : null;
    }

    private static string? NormalizeCoolTime(string cooldown)
    {
        var match = Regex.Match(cooldown, "(?<seconds>\\d+)");
        return match.Success ? match.Groups["seconds"].Value : cooldown;
    }

    private static string? ParseUseLimit(string effect, string cooldown)
    {
        var onceMatch = Regex.Match(cooldown, "（(?<once>1回きり)）");
        if (onceMatch.Success)
        {
            return "1";
        }

        var countMatch = Regex.Match(effect, "＜(?<count>\\d+)回＞");
        if (countMatch.Success)
        {
            return countMatch.Groups["count"].Value;
        }

        return null;
    }

    private static void AddValueIfColumnExists(
        Dictionary<string, object?> values,
        List<string> columns,
        object? value,
        params string[] columnCandidates)
    {
        if (value is null)
        {
            return;
        }

        var column = FindFirstExistingColumn(columns, columnCandidates);
        if (column is null)
        {
            return;
        }

        values[column] = value;
    }

    private static void AddUniqueKeyIfExists(List<string> keys, Dictionary<string, object?> values, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var key = values.Keys.FirstOrDefault(k => string.Equals(k, candidate, StringComparison.OrdinalIgnoreCase));
            if (key is not null)
            {
                keys.Add(key);
                return;
            }
        }
    }

    private static bool RowExists(SqliteConnection connection, string table, Dictionary<string, object?> values, List<string> keyColumns)
    {
        using var cmd = connection.CreateCommand();
        var conditions = new List<string>();

        for (var i = 0; i < keyColumns.Count; i++)
        {
            var col = keyColumns[i];
            var parameterName = $"@k{i}";
            conditions.Add($"{col} = {parameterName}");
            cmd.Parameters.AddWithValue(parameterName, values[col] ?? DBNull.Value);
        }

        cmd.CommandText = $"SELECT 1 FROM {table} WHERE {string.Join(" AND ", conditions)} LIMIT 1";
        return cmd.ExecuteScalar() is not null;
    }

    private static void InsertRow(SqliteConnection connection, string table, Dictionary<string, object?> values)
    {
        using var cmd = connection.CreateCommand();
        var columns = values.Keys.ToList();
        var parameters = columns.Select((_, i) => $"@p{i}").ToList();

        for (var i = 0; i < columns.Count; i++)
        {
            cmd.Parameters.AddWithValue(parameters[i], values[columns[i]] ?? DBNull.Value);
        }

        cmd.CommandText =
            $"INSERT INTO {table} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", parameters)})";
        cmd.ExecuteNonQuery();
    }

    private sealed record DiscipleInfo(
        string Name,
        string FullName,
        string? Title,
        string? Weapon,
        string? AttributeColor,
        string? Type,
        int? LightHp,
        int? LightAttack,
        int? DarkHp,
        int? DarkAttack,
        string? ReleaseDate,
        string? HowToGet,
        string SourceUrl);

    private sealed record MagicInfo(
        string Name,
        string Effect,
        string Range,
        string CooldownText,
        string? OwnerName,
        string? Form = null,
        MagicInfo? AlternateForm = null);
}
