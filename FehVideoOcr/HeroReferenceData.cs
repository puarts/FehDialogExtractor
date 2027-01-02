using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace FehVideoOcr;

/// <summary>
/// スタッフDB・原作キャラDB・スキルDBに登録された名前を使って、OCRの読み間違いを補正し、出典を絞り込む。
/// 新しい声優やイラストレーターは未登録のことがあるため、確実に1人に決まる場合だけ補正し、それ以外は注記に留める。
/// </summary>
public sealed class HeroReferenceData
{
    public const string StaffFileName = "feh-staff.sqlite3";
    public const string OriginalHeroesFileName = "feh-original_heroes.sqlite3";
    public const string SkillsFileName = "feh-skills.sqlite3";

    // 短い名前は1文字違いの別人が多い（近藤唯と近藤隆など）ため、自動では補正しない
    private const int MinCorrectableStaffNameLength = 4;

    // 他作品のキャラクターがゲスト出演する作品。本来の出典が別にあれば、そちらを優先する
    private static readonly HashSet<string> s_crossoverOrigins = ["エンゲージ", "シャドウズ", "幻影異聞録♯FE Encore"];

    // キーは比較用に正規化した名前、値はDBに登録されている表記
    private readonly Dictionary<string, string> _illustrators = [];
    private readonly Dictionary<string, string> _voiceActors = [];
    private readonly Dictionary<string, Character> _characters = [];

    private readonly Dictionary<string, (string Name, string Type)> _skills = [];
    private readonly HashSet<string> _skillParts = [];

    private sealed record Character(string Name, HashSet<string> Origins);

    /// <summary>フォルダ内にあるDBだけを読み込む。どちらもない場合は何も補正しない。</summary>
    /// <param name="skillDbPath">スキルDB。省略した場合はフォルダ内の既定の名前のもの</param>
    public static HeroReferenceData Load(string directory, string? skillDbPath = null)
    {
        var data = new HeroReferenceData();
        var staffPath = Path.Combine(directory, StaffFileName);
        if (File.Exists(staffPath))
            data.LoadStaff(staffPath);
        var charactersPath = Path.Combine(directory, OriginalHeroesFileName);
        if (File.Exists(charactersPath))
            data.LoadCharacters(charactersPath);
        var skillsPath = skillDbPath ?? Path.Combine(directory, SkillsFileName);
        if (File.Exists(skillsPath))
            data.LoadSkills(skillsPath);
        return data;
    }

    /// <summary>キャラクターが登場する作品を、heroes テーブルの origin の表記で返す。</summary>
    public IReadOnlyCollection<string> GetOrigins(string pureName)
    {
        if (!_characters.TryGetValue(NormalizeName(pureName), out var character))
            return [];
        var main = character.Origins.Except(s_crossoverOrigins).ToList();
        return main.Count > 0 ? main : character.Origins;
    }

    public bool IsKnownCharacter(string pureName) => _characters.ContainsKey(NormalizeName(pureName));

    public bool IsKnownVoiceActor(string name) => _voiceActors.ContainsKey(NormalizeText(name));

    public bool IsKnownIllustrator(string name) => _illustrators.ContainsKey(NormalizeText(name));

    public HeroInfo Correct(HeroInfo hero)
    {
        var notes = new List<string>(hero.Notes);
        var pureName = CorrectCharacterName(hero.PureName, hero.Origins, notes);
        var origins = hero.Origins;
        var knownOrigins = GetOrigins(pureName);
        if (origins.Count == 0 && knownOrigins.Count == 1)
        {
            origins = [.. knownOrigins];
            notes.Add("出典: ロゴから読めないため、原作キャラDBの作品から決定");
        }
        else if (origins.Count > 0 && knownOrigins.Count > 0 && !origins.Any(knownOrigins.Contains))
        {
            notes.Add($"出典: 原作キャラDBの作品（{string.Join("、", knownOrigins)}）と一致しません");
        }
        return hero with
        {
            PureName = pureName,
            Cvs = hero.Cvs.Select(x => CorrectStaffName("CV", x, _voiceActors, notes)).ToList(),
            Illustrators = hero.Illustrators.Select(x => CorrectStaffName("イラスト", x, _illustrators, notes)).ToList(),
            Origins = origins,
            Notes = notes,
        };
    }

    /// <summary>登録済みのスキルを、名前の候補の順に探す。</summary>
    internal HeroSkill? FindSkill(IReadOnlyList<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (_skills.TryGetValue(NormalizeSkillName(candidate), out var skill))
                return new HeroSkill(skill.Name, skill.Type, true);
        }
        return null;
    }

    /// <summary>読み間違いとみなせる、よく似た名前の登録済みスキルが1つだけある場合に返す。</summary>
    /// <param name="type">分からない場合は空</param>
    internal HeroSkill? FindSimilarSkill(string name, string type)
    {
        // 「攻撃速さの～」と「攻撃守備の～」、「～3」と「～4」、「初撃～」と「追撃～」のような違いは、読み間違いではなく別のスキル
        var normalized = NormalizeSkillName(name);
        var stats = GetStatCharacters(normalized);
        var nearest = FindNearest(normalized, _skills
            .Where(x => (type == "" || x.Value.Type == type) && GetStatCharacters(x.Key) == stats)
            .ToDictionary(x => x.Key, x => x.Key));
        return nearest.Count == 1 && _skills[nearest[0]] is var skill ? new HeroSkill(skill.Name, skill.Type, true) : null;
    }

    internal void AddSkill(string name, string type)
    {
        if (_skills.TryAdd(NormalizeSkillName(name), (name, type)))
            AddSkillParts(name);
    }

    /// <summary>「霹靂閃電・追撃鼓動」のような名前のうち、登録済みのスキルの「・」の前後にも現れる部分の数を返す。</summary>
    internal int CountKnownParts(string name) => GetSkillParts(name).Count(_skillParts.Contains);

    private void AddSkillParts(string name) => _skillParts.UnionWith(GetSkillParts(name));

    private static IEnumerable<string> GetSkillParts(string name) =>
        SkillName.Normalize(name).Split('・') is { Length: > 1 } parts ? parts.Select(NormalizeSkillName).Where(x => x != "") : [];

    /// <summary>「・」と「·」、「撃」と「擊」のような表記の違いを無視して比べるための文字列を返す。</summary>
    internal static string NormalizeSkillName(string name) =>
        string.Concat(NormalizeName(SkillName.Normalize(name)).Where(x => char.IsLetterOrDigit(x) || x == '+'));

    /// <summary>2つの名前の違いが、読み間違いの範囲かどうかを返す。</summary>
    internal static bool IsMisreadSkillName(string a, string b)
    {
        var (x, y) = (NormalizeSkillName(a), NormalizeSkillName(b));
        return GetStatCharacters(x) == GetStatCharacters(y) && GetEditDistance(x, y) <= GetMisreadLimit(Math.Min(x.Length, y.Length));
    }

    private static string GetStatCharacters(string name) =>
        string.Concat(name.Where(x => "攻撃速さ守備魔防大真初追近遠+".Contains(x) || char.IsDigit(x)));

    /// <summary>DBの pure_name（「|ルフレ女|」「|マルス|ルキナ|」など）に、画像から読んだ名前が含まれるかを返す。</summary>
    internal static bool ContainsPureName(string dbPureName, string pureName)
    {
        var name = NormalizeName(pureName);
        return dbPureName.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizeName)
            .Any(x => x == name || x == name + "男" || x == name + "女");
    }

    /// <summary>全角・半角、空白、大文字・小文字の違いを無視して比べるための文字列を返す。</summary>
    internal static string NormalizeText(string text) => string.Concat(text.Normalize(NormalizationForm.FormKC)
        .Where(x => !char.IsWhiteSpace(x) && x != '\u200B')).ToLowerInvariant();

    // ひらがなとカタカナの「へ」は見た目で区別できず、DBにも混在している
    private static string NormalizeName(string name) =>
        NormalizeText(name).Replace('へ', 'ヘ').Replace('べ', 'ベ').Replace('ぺ', 'ペ');

    private string CorrectCharacterName(string name, IReadOnlyList<string> origins, List<string> notes)
    {
        if (_characters.Count == 0)
            return name;
        var normalized = NormalizeName(name);
        if (_characters.TryGetValue(normalized, out var exact))
            return exact.Name;

        // ロゴから分かった作品に登場しないキャラクターは候補から外す
        var nearest = FindNearest(normalized, _characters
            .Where(x => origins.Count == 0 || x.Value.Origins.Overlaps(origins))
            .ToDictionary(x => x.Key, x => x.Value.Name));
        if (nearest.Count == 1)
        {
            notes.Add($"名前: 「{name}」を「{nearest[0]}」に補正");
            return nearest[0];
        }
        notes.Add($"名前: 「{name}」は原作キャラDBに未登録{FormatCandidates(nearest)}");
        return name;
    }

    private static string CorrectStaffName(string label, string name, Dictionary<string, string> staff, List<string> notes)
    {
        if (staff.Count == 0)
            return name;
        var normalized = NormalizeText(name);
        if (staff.TryGetValue(normalized, out var exact))
            return exact;

        var nearest = FindNearest(normalized, staff);
        if (nearest.Count == 1 && normalized.Length >= MinCorrectableStaffNameLength)
        {
            notes.Add($"{label}: 「{name}」を「{nearest[0]}」に補正");
            return nearest[0];
        }
        notes.Add($"{label}: 「{name}」はスタッフDBに未登録{FormatCandidates(nearest)}");
        return name;
    }

    private static string FormatCandidates(List<string> names) =>
        names.Count == 0 ? "" : $"（似た名前: {string.Join("、", names.Take(5))}）";

    /// <summary>許容する文字数の範囲で、最も近い名前をすべて返す。</summary>
    private static List<string> FindNearest(string text, Dictionary<string, string> names)
    {
        var limit = GetMisreadLimit(text.Length);
        var nearest = names
            .Where(x => Math.Abs(x.Key.Length - text.Length) <= limit)
            .Select(x => (Name: x.Value, Distance: GetEditDistance(text, x.Key)))
            .Where(x => x.Distance <= limit)
            .ToList();
        return nearest.Count == 0 ? [] : nearest
            .Where(x => x.Distance == nearest.Min(y => y.Distance))
            .Select(x => x.Name)
            .ToList();
    }

    private static int GetMisreadLimit(int length) => length switch { < 3 => 0, < 7 => 1, _ => 2 };

    internal static int GetEditDistance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var replaced = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(replaced, Math.Min(previous[j], current[j - 1]) + 1);
            }
            previous = current;
        }
        return previous[^1];
    }

    private void LoadStaff(string path)
    {
        foreach (var row in ReadRows(path, "SELECT charge, name, name_jp FROM staff"))
        {
            var charges = row[0].Split('|');
            foreach (var name in row.Skip(1).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim('\u200B', ' ')))
            {
                if (charges.Contains("Illustration"))
                    _illustrators.TryAdd(NormalizeText(name), name);
                if (charges.Contains("Voice Cast (Japanese)"))
                    _voiceActors.TryAdd(NormalizeText(name), name);
            }
        }
    }

    private void LoadCharacters(string path)
    {
        var rows = ReadRows(path, "SELECT name, series FROM original_heroes");
        var names = rows.Select(x => x[0]).ToHashSet();
        foreach (var row in rows.Where(x => !string.IsNullOrWhiteSpace(x[0])))
        {
            // 「ルフレ男」「ルフレ女」は画像では区別できないので、まとめて「ルフレ」として扱う
            var name = row[0];
            if ((name.EndsWith('男') && names.Contains(name[..^1] + "女"))
                || (name.EndsWith('女') && names.Contains(name[..^1] + "男")))
                name = name[..^1];

            var key = NormalizeName(name);
            if (!_characters.TryGetValue(key, out var character))
                _characters[key] = character = new Character(name, []);
            // series には「外伝」「0（サイファ）」など、origin では使わない作品名も含まれる
            character.Origins.UnionWith(row[1].Split('|')
                .Select(x => x == "外伝" ? "Echoes" : x)
                .Where(HeroOriginDetector.KnownOrigins.Contains));
        }
    }

    private void LoadSkills(string path)
    {
        // 聖印など、英雄が習得しない種類は除く
        foreach (var row in ReadRows(path, "SELECT name, type FROM skills"))
        {
            if (HeroSkillReader.TypeOrder.Contains(row[1]) && NormalizeSkillName(row[0]) != "")
                AddSkill(SkillName.Normalize(row[0]), row[1]);
        }
    }

    private static List<string[]> ReadRows(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string[]>();
        while (reader.Read())
            rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : reader.GetString(i)).ToArray());
        return rows;
    }
}
