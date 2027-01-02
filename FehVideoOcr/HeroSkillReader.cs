using System.Drawing;
using System.Text.RegularExpressions;
using FehOcr.Common;
using SnippingToolOcr;

namespace FehVideoOcr;

/// <summary>「習得可能スキル」の画面から読み取ったスキル。IsKnown はスキルDBに登録済みであることを表す。</summary>
public sealed record HeroSkill(string Name, string Type, bool IsKnown)
{
    /// <summary>読み間違いの可能性など、利用者に確認してほしい点。なければ空。</summary>
    public string Note { get; init; } = "";

    /// <summary>スキルが表示されていた画像。</summary>
    public ImageSource? Image { get; init; }

    /// <summary>奥義の発動カウント。奥義でない場合や読み取れない場合は -1。</summary>
    public int Count { get; init; } = -1;

    /// <summary>名前を何通りかに読んだ結果。それぞれ、アイコンの読み間違いを除いた候補を優先順に並べたもの。</summary>
    internal IReadOnlyList<IReadOnlyList<string>> Readings { get; init; } = [];

    /// <summary>名前の下に表示された説明文の行。</summary>
    public IReadOnlyList<Line> DescriptionLines { get; init; } = [];
}

/// <summary>「習得可能スキル」の画面から、英雄が習得するスキルの名前を読み取る。</summary>
internal static partial class HeroSkillReader
{
    /// <summary>heroes テーブルの skills 列に並べる順。</summary>
    public static readonly string[] TypeOrder = ["武器", "サポート", "奥義", "パッシブA", "パッシブB", "パッシブC"];

    // スキル名の文字は説明文のほぼ2倍の大きさで表示される
    private const float NameHeightRatio = 1.6f;

    // スキル名は画面の左側から始まる。右側から始まる行は、名前の途中からか、背景の戦闘画面の文字を読んだもの
    private const float MaxNameLeftRatio = 0.35f;

    // 同じ結果がこの回数以上あれば、読み間違いではないとみなす
    private const int MinStableCount = 3;

    private static readonly float[] s_rereadTextHeights = [30, 45, 90];

    /// <summary>画面に表示された順に、スキル名の行と、前後の表示から分かる種類を返す。名前にはアイコンの誤読が付いていることがある。</summary>
    public static List<(string Text, RectangleF Bounds, string Type, IReadOnlyList<Line> Details)> ReadNameLines(IReadOnlyList<Line> lines)
    {
        var items = lines
            .Select(x => (x.Text, Bounds: HeroInfoExtractor.GetBounds(x), Line: x))
            .OrderBy(x => x.Bounds.Top)
            .ToList();
        var title = items.FirstOrDefault(x => x.Text.Contains(FehDialogExtractor.Sevices.SkillInfoExtractor.SkillListTitle));
        if (title.Text is null)
            return [];

        // 紋章士英雄では、スキルの後に「紋章士効果」の説明が続く
        items = items.Where(x => x.Bounds.Top > title.Bounds.Bottom)
            .TakeWhile(x => !x.Text.Replace(" ", "").StartsWith("紋章士効果"))
            .ToList();
        if (items.Count == 0)
            return [];
        var textHeight = items.Select(x => x.Bounds.Height).Order().ElementAt(items.Count / 2);
        var nameIndexes = Enumerable.Range(0, items.Count)
            .Where(i => items[i].Bounds.Height > textHeight * NameHeightRatio && NameRegex().IsMatch(items[i].Text))
            .ToList();
        var names = nameIndexes.Select((index, i) =>
        {
            var end = i + 1 < nameIndexes.Count ? nameIndexes[i + 1] : items.Count;
            var details = items[index..end].Skip(1).Take(4).Select(x => x.Text.Replace(" ", "")).ToList();
            var type = details.Any(x => x.StartsWith("威力")) ? "武器"
                : details.Any(x => x.StartsWith("射程:") || x.StartsWith("射程：")) ? "サポート"
                : SlotRegex().Match(items[index].Text) is { Success: true } match ? "パッシブ" + match.Groups["slot"].Value.ToUpperInvariant()
                : "";
            IReadOnlyList<Line> descriptionLines = items[index..end].Skip(1)
                .Where(x => x.Bounds.Top > items[index].Bounds.Top + items[index].Bounds.Height / 2
                    && x.Bounds.Height < textHeight * NameHeightRatio && !HeaderRegex().IsMatch(x.Text))
                .Select(x => x.Line)
                .ToList();
            return (items[index].Text, items[index].Bounds, Type: type, descriptionLines);
        }).ToList();
        // 「C竜裂」のように奥義のアイコンがCと読まれることもあるので、A・B・Cの順に並ばないものは取り消す
        for (var i = 0; i < names.Count; i++)
        {
            if (names[i].Type.StartsWith("パッシブ")
                && names.Skip(i + 1).Any(x => x.Type != "" && Array.IndexOf(TypeOrder, x.Type) <= Array.IndexOf(TypeOrder, names[i].Type)))
                names[i] = names[i] with { Type = "" };
        }
        return names;
    }

    /// <summary>アイコンの誤読を取り除いた名前の候補を、確からしい順に返す。</summary>
    internal static IReadOnlyList<string> GetNameCandidates(string text, string type, bool isSpecial = false)
    {
        // 奥義の発動カウント「@2」「®3」が名前の後に続けて読まれることがある
        var name = SkillName.Normalize(CountRegex().Replace(HeroInfoExtractor.Normalize(text), ""));
        // 「凪」は「風」や「皿」と読まれることが多い。「～の風4」というスキルはない
        name = CalmRegex().Replace(name, "の凪$1");
        if (isSpecial)
            name = SpacedCountRegex().Replace(name, "");
        var candidates = new List<string>();
        if (type.StartsWith("パッシブ"))
            candidates.Add(SlotRegex().Replace(name, ""));
        // 「&重装の双氷」「E竜裂」のように、奥義や補助のアイコンが記号や英字1、2文字として読まれることがある
        candidates.Add(IconRegex().Replace(name, ""));
        candidates.Add(name);
        if (type == "")
        {
            // 奥義のアイコンは「多」「ご」などと読まれることもある。「真運命を変える!」の「真」などは名前の一部なので残す
            candidates.Add(SpecialIconRegex().Replace(name, ""));
            candidates.Add(SpacedCountRegex().Replace(name, ""));
        }
        return candidates.Where(x => x != "").Distinct().ToList();
    }

    public static List<HeroSkill> Read(ImageSource source, IReadOnlyList<Line> lines, Ocr ocr, HeroReferenceData? referenceData)
    {
        using var image = source.OpenBitmap();
        var skills = new List<HeroSkill>();
        foreach (var (text, bounds, type, descriptionLines) in ReadNameLines(lines))
        {
            var isSpecial = type == "" && GetNextType(skills) == "奥義";
            var readings = new List<IReadOnlyList<string>>();
            if (bounds.Left < image.Width * MaxNameLeftRatio)
                readings.Add(GetNameCandidates(text, type, isSpecial));
            var counts = GetCounts(lines, bounds.Top + bounds.Height / 2).ToList();
            var skill = readings.Count == 0 ? null : referenceData?.FindSkill(readings[0]);
            if (skill is null)
            {
                // 読み間違いか新しいスキルかを見分けるため、大きさを変えて名前の行だけを読み直す
                var area = RectangleF.FromLTRB(0, bounds.Top - bounds.Height * 0.4f, image.Width, bounds.Bottom + bounds.Height * 0.4f);
                foreach (var textHeight in s_rereadTextHeights)
                {
                    var areaLines = HeroNameReader.ReadArea(image, area, textHeight / bounds.Height, ocr);
                    counts.AddRange(GetCounts(areaLines, textHeight * 0.9f));
                    var line = areaLines
                        .Where(x => NameRegex().IsMatch(x.Text)
                            && HeroInfoExtractor.GetBounds(x).Left < image.Width * textHeight / bounds.Height * MaxNameLeftRatio)
                        .MaxBy(x => HeroInfoExtractor.GetBounds(x).Height);
                    if (line != null)
                        readings.Add(GetNameCandidates(line.Text, type, isSpecial));
                }
                if (readings.Count == 0)
                    continue;
                skill = Decide(readings, type, referenceData);
            }
            var skillType = skill.Type != "" ? skill.Type : GetNextType(skills);
            skills.Add(skill with
            {
                Type = skillType,
                Image = source,
                Readings = readings,
                Count = skillType == "奥義" && counts.Count > 0 ? counts.GroupBy(x => x).MaxBy(x => x.Count())!.Key : -1,
                DescriptionLines = descriptionLines,
            });
        }
        return skills;
    }

    /// <summary>スキル名の行の右にある奥義カウントを読む。手前のアイコンは「@」「G」「3」などと読まれる。</summary>
    private static IEnumerable<int> GetCounts(IReadOnlyList<Line> lines, float centerY) => lines
        .Where(x => HeroInfoExtractor.GetBounds(x) is var bounds && bounds.Top < centerY && bounds.Bottom > centerY)
        .Select(x => SpecialCountRegex().Match(x.Text))
        .Where(x => x.Success)
        .Select(x => int.Parse(x.Groups["count"].Value));

    /// <summary>
    /// 何通りかに読んだ結果から、スキルを決める。新しいスキルが登録済みのものとよく似ていることもあるので、
    /// 読み取り結果が安定していれば新しいスキルとし、安定しない場合だけ登録済みの名前に直す。
    /// </summary>
    internal static HeroSkill Decide(IReadOnlyList<IReadOnlyList<string>> readings, string type, HeroReferenceData? referenceData)
    {
        var groups = readings.Select(x => x[0]).GroupBy(HeroReferenceData.NormalizeSkillName).OrderByDescending(x => x.Count()).ToList();
        var top = groups[0];
        // 読み取り結果がばらつく場合は、「霹靂閃電・追撃鼓動」のように「・」の前後が登録済みのスキルにもあるものを優先する
        if (top.Count() < MinStableCount && referenceData != null)
            top = groups.MaxBy(x => referenceData.CountKnownParts(x.First()))!;
        var name = top.First();
        var known = readings.Select(x => referenceData?.FindSkill(x)).FirstOrDefault(x => x != null);
        if (known != null && (top.Count() == 1 || !IsExtendedName(top.Key, HeroReferenceData.NormalizeSkillName(known.Name))))
            return known;

        var similar = referenceData?.FindSimilarSkill(name, type);
        // 登録済みの名前に文字が加わっているものは、2回同じに読めれば新しいスキルとする
        var isStable = top.Count() * 2 >= readings.Count
            && top.Count() >= (similar != null && IsExtendedName(top.Key, HeroReferenceData.NormalizeSkillName(similar.Name)) ? 2 : MinStableCount);
        if (similar != null && !isStable)
            return similar with { Note = $"「{name}」と読み取りましたが、登録済みの「{similar.Name}」とみなしました" };
        return new HeroSkill(name, type, false)
        {
            // 「死んでほしいの」と「死んでほしいの・神」のように、片方が他方を含むものは別のスキル
            Note = similar != null && !name.Contains(similar.Name) && !similar.Name.Contains(name) ? $"「{name}」を新しいスキルとしましたが、登録済みの「{similar.Name}」とよく似ています"
                : top.Count() == 1 ? $"「{name}」の名前は確実ではありません（ほかの読み取り結果: {string.Join("、", readings.Select(x => x[0]).Distinct().Skip(1))}）"
                : "",
        };
    }

    // 「真運命を変える!」は「運命を変える!」とは別のスキル。一方、前に付いたかな1文字などはアイコンの読み間違い
    private static bool IsExtendedName(string name, string knownName) =>
        name.Length > knownName.Length && name.Contains(knownName)
        && !(name.EndsWith(knownName) && IconLetterRegex().IsMatch(name[..^knownName.Length]));

    // 種類を表すアイコンを読めなくても、奥義より後は必ずA・B・Cの順に並ぶ
    private static string GetNextType(List<HeroSkill> skills)
    {
        var special = Array.IndexOf(TypeOrder, "奥義");
        var previous = skills.Count == 0 ? -1 : Array.IndexOf(TypeOrder, skills[^1].Type);
        return TypeOrder[Math.Clamp(previous + 1, special, TypeOrder.Length - 1)];
    }

    /// <summary>複数の画像から読んだスキルをまとめ、DBに登録する順に並べる。</summary>
    public static List<HeroSkill> Merge(IEnumerable<HeroSkill> skills, HeroReferenceData? referenceData = null)
    {
        var groups = new List<List<HeroSkill>>();
        foreach (var skill in skills)
        {
            // 同じスキルが続きの画面にも表示されることがある
            var group = groups.FirstOrDefault(x => x.Any(y => IsSameSkill(y, skill)));
            if (group is null)
                groups.Add([skill]);
            else
                group.Add(skill);
        }
        return groups
            .Select(x => MergeGroup(x, referenceData))
            .OrderBy(x => Array.IndexOf(TypeOrder, x.Type))
            .ToList();
    }

    private static HeroSkill MergeGroup(List<HeroSkill> group, HeroReferenceData? referenceData)
    {
        var best = group.OrderByDescending(x => x.IsKnown).ThenByDescending(x => group.Count(y => y.Name == x.Name)).First();
        // 画像ごとに決めた名前ではなく、すべての画像の読み取り結果を合わせて決め直す
        if (group.Count > 1 && !group.Any(IsExactlyKnown) && group.All(x => x.Readings.Count > 0))
        {
            var decided = Decide(group.SelectMany(x => x.Readings).ToList(), best.Type, referenceData);
            best = (group.FirstOrDefault(x => x.Name == decided.Name) ?? best) with
            {
                Name = decided.Name,
                Type = decided.Type,
                IsKnown = decided.IsKnown,
                Note = decided.Note,
            };
        }
        return best.Count < 0 ? best with { Count = group.Max(x => x.Count) } : best;
    }

    // 登録済みの名前をそのまま読めたもの。似た名前に直した場合は Note が付く
    private static bool IsExactlyKnown(HeroSkill skill) => skill.IsKnown && skill.Note == "";

    public static bool IsSameSkill(HeroSkill a, HeroSkill b)
    {
        if (a.Name == b.Name)
            return true;
        if (a.Type != b.Type || (IsExactlyKnown(a) && IsExactlyKnown(b)))
            return false;
        // 決めた名前が違っても、読み取り結果のどれかが似ていれば同じスキルとみなす
        return GetNames(a).Any(x => GetNames(b).Any(y => HeroReferenceData.IsMisreadSkillName(x, y)));

        static IEnumerable<string> GetNames(HeroSkill skill) =>
            skill.Readings.Count == 0 ? [skill.Name] : skill.Readings.Select(x => x[0]).Distinct();
    }

    // 「A」だけの行や「35」のような数字だけの行は、スキル名ではなくアイコン
    [GeneratedRegex(@"[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}]{2}|[A-Za-z]{3}")]
    private static partial Regex NameRegex();

    // パッシブの種類を表すA・B・C。手前のアイコンが「P」「垂」「い」などの文字として読まれることがある
    [GeneratedRegex(@"^\s*[^\sABC]{0,2}\s*(?<slot>[ABCc])(?![A-Za-z:])\s*")]
    private static partial Regex SlotRegex();

    [GeneratedRegex(@"\s*[@®©]\s*\d?\s*$")]
    private static partial Regex CountRegex();

    [GeneratedRegex(@"の[風皿](\d)$")]
    private static partial Regex CalmRegex();

    [GeneratedRegex(@"^\s*威力|^\s*射程\s*[:：]")]
    private static partial Regex HeaderRegex();

    // 「35」「G3」のようにアイコンと数字だけの行か、「月虹@2」「月虹 2」のように名前に続くもの
    [GeneratedRegex(@"^[^\p{IsHiragana}\p{IsKatakana}]{0,2}?(?<count>[1-6])\s*$|[\s@®©](?<count>[1-6])\s*$")]
    private static partial Regex SpecialCountRegex();

    [GeneratedRegex(@"^[多ご巴ら]\s*")]
    private static partial Regex SpecialIconRegex();

    [GeneratedRegex(@"^[\p{IsHiragana}\p{IsKatakana}A-Za-z0-9]$")]
    private static partial Regex IconLetterRegex();

    [GeneratedRegex(@"\s+\d$")]
    private static partial Regex SpacedCountRegex();

    [GeneratedRegex(@"^(?:[A-Za-z0-9]{1,2}(?![A-Za-z0-9])|[^\p{L}\p{N}]){1,2}\s*")]
    private static partial Regex IconRegex();
}
