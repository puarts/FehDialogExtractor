using System.Drawing;
using System.Text.RegularExpressions;
using FehDialogExtractor.Sevices;
using FehOcr.Common;
using Microsoft.Data.Sqlite;
using SnippingToolOcr;

namespace FehVideoOcr;

/// <summary>
/// キャラクター紹介画像から抽出した情報。アイコンを判定できなかった場合、WeaponType と MoveType は空文字になる。
/// </summary>
public sealed record HeroInfo(
    string PureName,
    IReadOnlyList<string> Illustrators,
    IReadOnlyList<string> Cvs,
    string WeaponType = "",
    string MoveType = "")
{
    /// <summary>二つ名（「最後の眷属」など）。読み取れなかった場合は空。</summary>
    public string Epithet { get; init; } = "";

    /// <summary>二つ名の前に表示された種類（「魔器」「響心」など）。表示されなかった場合は空。</summary>
    public string DisplayedKind { get; init; } = "";

    /// <summary>超英雄かどうか。「浴衣」などを含む正式な名前は画像に表示されない。</summary>
    public bool IsSeasonalHero { get; init; }

    /// <summary>「新英雄 参戦!」と表示された動画の英雄かどうか。</summary>
    public bool IsNewHero { get; init; }

    /// <summary>伝承・救世英雄（火・水・地・風）と神階英雄（光・闇・天・理）のシーズン。それ以外の英雄は空。</summary>
    public string Season { get; init; } = "";

    /// <summary>「魔器」「伝承」など。通常の英雄は空。表示を読み取れなかった場合はシーズンから決める。</summary>
    public string Kind => DisplayedKind != "" ? DisplayedKind : Season switch
    {
        "火" or "水" or "地" or "風" => "伝承",
        "光" or "闇" or "天" or "理" => "神階",
        _ => "",
    };

    /// <summary>DBの special_type 列の値。シーズンを読み取れなかった伝承英雄などは空。</summary>
    public string SpecialType => Kind is "伝承" or "神階" or "救世" ? (Season == "" ? "" : Kind + Season) : Kind;

    /// <summary>DBの how_to_get 列の値。種類が分からない場合は空。</summary>
    public string HowToGet => IsSeasonalHero ? "超英雄" : Kind switch
    {
        "" => IsNewHero ? "ガチャ" : "",
        "伝承" or "神階" => Kind + "英雄ガチャ",
        "開花" or "双界" or "比翼" => "ガチャ",
        _ => Kind + "英雄",
    };

    /// <summary>DBに登録する名前。超英雄の名前は種類ではなく「浴衣」などで始まるが、画像だけでは分からない。</summary>
    public string Name => IsSeasonalHero ? PureName : Kind + PureName;

    /// <summary>原作タイトル。判定できなかった場合は空。</summary>
    public IReadOnlyList<string> Origins { get; init; } = [];

    /// <summary>習得するスキルの名前。武器・補助・奥義・A・B・Cの順。</summary>
    public IReadOnlyList<string> Skills { get; init; } = [];

    /// <summary>名前を確実に読み取れたかどうか。false の場合はDBに登録しない。</summary>
    public bool IsNameReliable { get; init; } = true;

    /// <summary>補正した内容や、確認が必要な点。</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>属性（赤・青・緑・無）。武器種から一意に決まる。DBでは type 列に入る。</summary>
    public string Color => WeaponType switch
    {
        "" => "",
        "剣" => "赤",
        "槍" => "青",
        "斧" => "緑",
        _ when WeaponType[0] is '赤' or '青' or '緑' => WeaponType[..1],
        _ => "無",
    };
}

/// <summary>1人の英雄に使った画像の名前とその情報。Hero が null で Skills がある場合は、紹介画像を読み取れなかった英雄のスキル。</summary>
public sealed record HeroScene(IReadOnlyList<string> ImageNames, HeroInfo? Hero)
{
    public IReadOnlyList<HeroSkill> Skills { get; init; } = [];
}

/// <summary>登録済みの英雄。Illustrator は1人目だけを入れる。</summary>
public sealed record RegisteredHero(string Name, string Epithet, string Illustrator)
{
    public long Id { get; init; }

    /// <summary>DBの skills 列の値（「|武器|奥義|」など）。未登録の場合は空。</summary>
    public string Skills { get; init; } = "";

    /// <summary>DBの special_type 列の値（「|魔器|」など）。未登録の場合は空。</summary>
    public string SpecialType { get; init; } = "";

    public string HowToGet { get; init; } = "";
}

public static partial class HeroInfoExtractor
{
    private const double IconScoreThreshold = 0.7;

    // シーズンアイコンはない英雄のほうが多い。ある画像では0.92以上、ない画像では0.7以下になる
    private const double SeasonScoreThreshold = 0.82;

    // 伝承英雄などと分かっていればアイコンは必ずあるので、ほかのアイコンに隠れて一致度が下がったものも認める
    private const double KnownKindSeasonScoreThreshold = 0.6;

    private static readonly Dictionary<string, string> s_kindSeasons = new() { ["伝承"] = "火水地風", ["救世"] = "火水地風", ["神階"] = "光闇天理" };

    /// <summary>キャラクター紹介画像でない場合は null を返す。</summary>
    /// <param name="referenceData">指定した場合、登録済みの名前を使ってOCR結果を補正する</param>
    public static HeroInfo? ExtractHeroInfo(
        ImageSource source, HeroIconClassifier classifier, HeroReferenceData? referenceData = null)
    {
        var ocr = new Ocr();
        if (!ocr.IsAvailable)
            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

        return ReadImage(source, ocr.ConvertToText(source), ocr, classifier) is { } image
            ? MergeImages([image], ocr, referenceData)
            : null;
    }

    /// <summary>
    /// 表示順に並んだ画像から英雄を抽出する。同じ英雄の紹介画像が続く場合は、読み取り結果の多数決で1人にまとめる。
    /// 二つ名は紹介画像に載らないため直前の画像から、スキルは次の英雄までに表示される「習得可能スキル」の画像から読み取る。
    /// 使わなかった画像は Hero が null、Skills が空になる。
    /// </summary>
    public static IEnumerable<HeroScene> ExtractHeroInfos(
        IEnumerable<ImageSource> sources, HeroIconClassifier classifier, HeroReferenceData? referenceData = null)
    {
        var ocr = new Ocr();
        if (!ocr.IsAvailable)
            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

        var tracker = new HeroEpithetTracker();
        var images = new List<HeroImage>();
        var skillImageNames = new List<string>();
        var skills = new List<HeroSkill>();
        HeroInfo? hero = null;
        // 次の英雄の種類が表示されたら、それ以降の「比翼スキル」などは次の英雄のもの。
        // 二つ名は、戦闘画面の文字を誤って読むことがあるので使わない
        var isNextHeroStarted = false;

        HeroInfo CreateHero()
        {
            var merged = MergeImages(images, ocr, referenceData);
            return merged with
            {
                Season = merged.Season == "" && s_kindSeasons.TryGetValue(tracker.GetKind(merged.PureName), out var seasons)
                    ? GetBestType(images.Select(x => x.Season).Where(x => x.Type != "" && seasons.Contains(x.Type)), KnownKindSeasonScoreThreshold)
                    : merged.Season,
                Epithet = tracker.GetEpithet(merged.PureName),
                DisplayedKind = tracker.GetKind(merged.PureName),
                IsSeasonalHero = tracker.IsSeasonalHero,
                IsNewHero = tracker.IsNewHero,
            };
        }

        // 紹介画像がない場合は、スキルだけを返す
        HeroScene CompleteHero()
        {
            var result = images.Count == 0 ? null : hero ?? CreateHero();
            var merged = HeroSkillReader.Merge(skills, referenceData);
            string[] imageNames = [.. images.Select(x => x.Source.Name), .. skillImageNames];
            images.Clear();
            skillImageNames.Clear();
            skills.Clear();
            hero = null;
            isNextHeroStarted = false;
            return new HeroScene(imageNames, result is null ? null : result with { Skills = merged.Select(x => x.Name).ToList() })
            {
                Skills = merged,
            };
        }

        foreach (var source in sources)
        {
            var lines = ocr.ConvertToText(source);
            if (ReadImage(source, lines, ocr, classifier) is { } image)
            {
                if (skillImageNames.Count > 0 || (images.Count > 0 && !IsSameHero(images, image)))
                    yield return CompleteHero();
                images.Add(image);
                hero = null;
                isNextHeroStarted = false;
                continue;
            }

            // 二つ名は次の英雄のものに変わることがあるので、紹介画像が終わった時点で決める
            if (images.Count > 0)
                hero ??= CreateHero();
            if (SkillInfoExtractor.IsSkillInfoImage(lines))
            {
                var newSkills = HeroSkillReader.Read(source, lines, ocr, referenceData);
                // 武器が2つあれば、紹介画像を認識できなかった別の英雄のスキル
                if (HasOtherWeapon(skills, newSkills))
                    yield return CompleteHero();
                skills.AddRange(newSkills);
                skillImageNames.Add(source.Name);
                continue;
            }
            if (HeroKindReader.ReadDuoSkill(lines) is { Length: > 0 } duoKind)
            {
                if (hero is { DisplayedKind: "" } && !isNextHeroStarted)
                    hero = hero with { DisplayedKind = duoKind };
                tracker.AddOtherImage([]);
            }
            else if (HeroKindReader.Read(lines, source.GetSize()) is { Length: > 0 } kind)
            {
                tracker.AddKindImage(kind);
                isNextHeroStarted = true;
            }
            else
            {
                tracker.AddOtherImage(HeroEpithetReader.Read(source, lines, ocr));
            }
            yield return new HeroScene([source.Name], null);
        }
        if (images.Count > 0 || skillImageNames.Count > 0)
            yield return CompleteHero();
    }

    private static bool HasOtherWeapon(IReadOnlyList<HeroSkill> skills, IReadOnlyList<HeroSkill> newSkills) =>
        skills.FirstOrDefault(x => x.Type == "武器") is { } weapon
        && newSkills.Any(x => x.Type == "武器" && !HeroSkillReader.IsSameSkill(weapon, x));

    /// <summary>1枚の紹介画像から読み取った、補正前の情報。</summary>
    internal sealed record HeroImage(
        ImageSource Source,
        IReadOnlyList<Line> Lines,
        RectangleF NameBounds,
        IReadOnlyList<string> Names,
        IReadOnlyList<string> Cvs,
        IReadOnlyList<string> Illustrators,
        IconMatch Weapon,
        IconMatch Move,
        IconMatch Season);

    private static HeroImage? ReadImage(ImageSource source, IReadOnlyList<Line> lines, Ocr ocr, HeroIconClassifier classifier)
    {
        if (ParseLines(lines) is not var (hero, nameBounds))
            return null;

        var cvBounds = GetBounds(lines.First(x => CvRegex().IsMatch(x.Text)));
        var (weapon, move) = classifier.Classify(source, nameBounds);
        var season = classifier.ClassifySeason(source, nameBounds);
        Console.WriteLine($"{hero.PureName}: {weapon}, {move}, {season}");
        return new HeroImage(source, lines, nameBounds, [hero.PureName, .. HeroNameReader.Read(source, cvBounds, ocr)],
            hero.Cvs, hero.Illustrators, weapon, move, season);
    }

    /// <summary>
    /// 直前の紹介画像と同じ英雄かどうかを返す。名前は読み間違えやすいので、声優とイラストレーターが同じことを条件にし、
    /// 名前かアイコンのどちらかが合えば同じとみなす。
    /// </summary>
    internal static bool IsSameHero(IReadOnlyList<HeroImage> images, HeroImage image) => images.Any(x =>
        IsSimilarText(string.Concat(x.Cvs), string.Concat(image.Cvs))
        && IsSimilarText(string.Concat(x.Illustrators), string.Concat(image.Illustrators))
        && (x.Names.Intersect(image.Names).Any() || (x.Weapon.Type == image.Weapon.Type && x.Move.Type == image.Move.Type)));

    private static HeroInfo MergeImages(IReadOnlyList<HeroImage> images, Ocr ocr, HeroReferenceData? referenceData)
    {
        var names = images.SelectMany(x => x.Names).ToList();
        var (name, nameCount) = HeroNameReader.Vote(names, x => referenceData?.IsKnownCharacter(x) ?? false);
        var origins = images
            .Select(x => HeroOriginDetector.Detect(x.Source, x.Lines, x.NameBounds, ocr, referenceData?.GetOrigins(name) ?? []))
            .Where(x => x.Count > 0);
        var hero = new HeroInfo(
            name,
            VoteNames(images.Select(x => x.Illustrators), x => referenceData?.IsKnownIllustrator(x) ?? false),
            VoteNames(images.Select(x => x.Cvs), x => referenceData?.IsKnownVoiceActor(x) ?? false),
            GetBestType(images.Select(x => x.Weapon), IconScoreThreshold),
            GetBestType(images.Select(x => x.Move), IconScoreThreshold))
        {
            Season = GetBestType(images.Select(x => x.Season), SeasonScoreThreshold),
            Origins = VoteNames(origins, _ => false),
        };
        hero = referenceData?.Correct(hero) ?? hero;

        // 未登録の新キャラもいるので、原作キャラDBになくても、同じ名前が2回以上読まれていれば正しいとみなす
        if (nameCount >= 2 || referenceData?.IsKnownCharacter(hero.PureName) == true)
            return hero;
        return hero with
        {
            IsNameReliable = false,
            Notes = [.. hero.Notes, $"名前: 読み取り結果が一致しません（{string.Join("、", names.Distinct())}）"],
        };
    }

    /// <summary>最も多く読まれた組み合わせを返す。登録済みの名前だけでできているものを優先する。</summary>
    private static IReadOnlyList<string> VoteNames(IEnumerable<IReadOnlyList<string>> candidates, Func<string, bool> isKnown) =>
        candidates
            .GroupBy(x => string.Join('|', x))
            .OrderByDescending(x => x.First().All(isKnown))
            .ThenByDescending(x => x.Count())
            .FirstOrDefault()?.First() ?? [];

    private static string GetBestType(IEnumerable<IconMatch> matches, double threshold) =>
        matches.MaxBy(x => x.Score) is { } best && best.Score >= threshold ? best.Type : "";

    /// <summary>OCR結果から名前・CV・イラストレーターを取り出す。揃わない場合は null を返す。</summary>
    internal static (HeroInfo Hero, RectangleF NameBounds)? ParseLines(IReadOnlyList<Line> lines)
    {
        var cvLine = lines.FirstOrDefault(x => CvRegex().IsMatch(x.Text));
        var illustratorLine = lines.FirstOrDefault(x => IllustratorRegex().IsMatch(x.Text));
        if (cvLine is null || illustratorLine is null)
            return null;

        var cvBounds = GetBounds(cvLine);
        var nameLine = HeroNameReader.FindNameLine(lines, cvBounds.Top, cvBounds.Height);
        if (nameLine is null)
            return null;

        // 双界英雄などは「CV:○○」の次の行に「with △△」と続く
        var illustratorTop = GetBounds(illustratorLine).Top;
        var cvs = SplitNames(CvRegex().Replace(cvLine.Text, ""))
            .Concat(lines
                .Where(x => WithRegex().IsMatch(x.Text)
                    && GetBounds(x).Top > cvBounds.Top
                    && GetBounds(x).Top < illustratorTop)
                .OrderBy(x => GetBounds(x).Top)
                .SelectMany(x => SplitNames(x.Text)))
            .ToList();
        var illustrators = SplitNames(IllustratorRegex().Replace(illustratorLine.Text, ""));
        if (cvs.Count == 0 || illustrators.Count == 0)
            return null;

        return (new HeroInfo(Normalize(nameLine.Text), illustrators, cvs), GetBounds(nameLine));
    }

    /// <summary>
    /// 登録済みの同名・同CVの英雄から出典を推定する。出典が1通りに決まらない場合は空を返す。
    /// 蒼炎の軌跡と暁の女神の両方に登場する人物などでは外れることがある。
    /// </summary>
    public static IReadOnlyList<string> EstimateOriginsFromSqlite3Db(HeroInfo hero, string dbPath)
    {
        using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT pure_name, origin FROM heroes WHERE cv = @cv AND pure_name <> '' AND origin <> ''";
        command.Parameters.AddWithValue("@cv", ToDbList(hero.Cvs));
        using var reader = command.ExecuteReader();
        var origins = new HashSet<string>();
        while (reader.Read())
        {
            if (HeroReferenceData.ContainsPureName(reader.GetString(0), hero.PureName))
                origins.Add(reader.GetString(1));
        }
        return origins.Count == 1 ? origins.Single().Split('|') : [];
    }

    /// <summary>
    /// 登録済みの同じ英雄を探す。見つからない場合は Registered が null になる。
    /// SameTypeHeroes は pure_name・武器種・移動タイプが同じ別の英雄で、多くは別バージョンだが、読み間違いによる重複の可能性もある。
    /// </summary>
    public static (RegisteredHero? Registered, IReadOnlyList<RegisteredHero> SameTypeHeroes) FindRegisteredHero(HeroInfo hero, string dbPath)
    {
        using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        connection.Open();
        var heroes = ReadSameTypeHeroes(connection, hero);
        var registered = FindSameHero(heroes, hero);
        return (registered, heroes.Where(x => x != registered).ToList());
    }

    /// <summary>
    /// 英雄を heroes テーブルに追加する。登録済みの場合は何もせず false を返す。
    /// 特殊な英雄の name は「伝承○○」「魔器○○」などとする。
    /// 超英雄などは画像に「浴衣」などを含む正式な名前がないため、認識した名前を仮に入れる。
    /// </summary>
    public static bool AddHeroToSqlite3Db(HeroInfo hero, string dbPath)
    {
        if (hero.WeaponType == "" || hero.MoveType == "")
            throw new ArgumentException($"武器種または移動タイプが未判定です: {hero.PureName}", nameof(hero));
        if (!hero.IsNameReliable)
            throw new ArgumentException($"名前を確実に読み取れていません: {hero.PureName}", nameof(hero));

        using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadWrite");
        connection.Open();
        if (FindSameHero(ReadSameTypeHeroes(connection, hero), hero) != null)
            return false;

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO heroes (name, pure_name, epithet, illustrator, cv, weapon_type, move_type, type, origin, special_type, how_to_get, skills)
            VALUES (@name, @pureName, @epithet, @illustrator, @cv, @weaponType, @moveType, @type, @origin, @specialType, @howToGet, @skills)
            """;
        command.Parameters.AddWithValue("@name", hero.Name);
        command.Parameters.AddWithValue("@pureName", ToDbList([hero.PureName]));
        command.Parameters.AddWithValue("@epithet", hero.Epithet == "" ? DBNull.Value : hero.Epithet);
        command.Parameters.AddWithValue("@illustrator", ToDbList(hero.Illustrators));
        command.Parameters.AddWithValue("@cv", ToDbList(hero.Cvs));
        command.Parameters.AddWithValue("@weaponType", hero.WeaponType);
        command.Parameters.AddWithValue("@moveType", hero.MoveType);
        command.Parameters.AddWithValue("@type", hero.Color);
        command.Parameters.AddWithValue("@origin", string.Join('|', hero.Origins));
        command.Parameters.AddWithValue("@specialType", hero.SpecialType == "" ? DBNull.Value : ToDbList([hero.SpecialType]));
        command.Parameters.AddWithValue("@howToGet", hero.HowToGet == "" ? DBNull.Value : hero.HowToGet);
        command.Parameters.AddWithValue("@skills", hero.Skills.Count == 0 ? DBNull.Value : ToDbList(hero.Skills));
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>抽出したスキルのうち、登録済みの英雄の skills 列にないものを返す。</summary>
    public static IReadOnlyList<string> GetUnregisteredSkills(HeroInfo hero, RegisteredHero registered)
    {
        var names = registered.Skills.Split('|').Select(HeroReferenceData.NormalizeSkillName).ToHashSet();
        return hero.Skills.Where(x => !names.Contains(HeroReferenceData.NormalizeSkillName(x))).ToList();
    }

    /// <summary>
    /// 登録済みの英雄の skills 列が空の場合だけ、抽出したスキルを書き込む。
    /// 登録済みの値には、動画の後で追加されたスキルなど手動で補ったものがあるので上書きしない。
    /// </summary>
    /// <returns>書き込んだ場合は true。</returns>
    public static bool FillSkillsInSqlite3Db(HeroInfo hero, string dbPath)
    {
        if (hero.Skills.Count == 0 || !hero.IsNameReliable)
            return false;
        using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadWrite");
        connection.Open();
        if (FindSameHero(ReadSameTypeHeroes(connection, hero), hero) is not { Skills: "" } registered)
            return false;
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE heroes SET skills = @skills WHERE id = @id AND coalesce(skills, '') = ''";
        command.Parameters.AddWithValue("@skills", ToDbList(hero.Skills));
        command.Parameters.AddWithValue("@id", registered.Id);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>登録済みの英雄の special_type と how_to_get が空なら追記する。すでに入っている値は変更しない。</summary>
    /// <returns>追記した列名</returns>
    public static IReadOnlyList<string> FillKindInSqlite3Db(HeroInfo hero, string dbPath)
    {
        if (!hero.IsNameReliable)
            return [];
        using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadWrite");
        connection.Open();
        if (FindSameHero(ReadSameTypeHeroes(connection, hero), hero) is not { } registered)
            return [];
        var filled = new List<string>();
        foreach (var (column, value) in new[]
        {
            ("special_type", hero.SpecialType == "" ? "" : ToDbList([hero.SpecialType])),
            ("how_to_get", hero.HowToGet),
        })
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"UPDATE heroes SET {column} = @value WHERE id = @id AND coalesce({column}, '') = ''";
            command.Parameters.AddWithValue("@value", value);
            command.Parameters.AddWithValue("@id", registered.Id);
            if (value != "" && command.ExecuteNonQuery() > 0)
                filled.Add(column);
        }
        return filled;
    }

    /// <summary>
    /// 二つ名は、pure_name・武器種・移動タイプが同じ英雄の間で重複しないので、両方に二つ名があればそれで判定する。
    /// 二つ名が分からない場合は、イラストレーターで判定する。
    /// </summary>
    private static RegisteredHero? FindSameHero(IReadOnlyList<RegisteredHero> heroes, HeroInfo hero)
    {
        var epithet = NormalizeEpithet(hero.Epithet);
        if (epithet == "")
            return heroes.FirstOrDefault(x => HasSameIllustrator(x, hero));

        return heroes.FirstOrDefault(x => NormalizeEpithet(x.Epithet) == epithet)
            // 「神竜の王子」と「神竜の王女」のように1文字違いの別人もいるので、似ているだけの場合はイラストレーターも確かめる
            ?? heroes.FirstOrDefault(x => HasSameIllustrator(x, hero)
                && (x.Epithet == "" || IsSimilarText(NormalizeEpithet(x.Epithet), epithet)
                    // 2行の二つ名は、1行しか読めないことがある
                    || (epithet.Length >= 3 && NormalizeEpithet(x.Epithet).Contains(epithet))));
    }

    // 2人目以降は後から追加された神装のイラストレーターで、紹介画像には載らないため、1人目だけを比べる
    internal static bool HasSameIllustrator(RegisteredHero registered, HeroInfo hero) =>
        HeroReferenceData.NormalizeText(registered.Illustrator) == HeroReferenceData.NormalizeText(hero.Illustrators[0]);

    // 読み間違えても多くの文字は合うので、半分以上が一致すれば同じとみなす
    internal static bool IsSimilarText(string a, string b) =>
        HeroReferenceData.GetEditDistance(a, b) * 2 <= Math.Min(a.Length, b.Length);

    private static string NormalizeEpithet(string epithet) =>
        string.Concat(HeroReferenceData.NormalizeText(epithet).Where(char.IsLetterOrDigit));

    // 敵専用の「○○(敵)」は、後から味方として実装された英雄と二つ名まで同じことがあるので除く
    private static List<RegisteredHero> ReadSameTypeHeroes(SqliteConnection connection, HeroInfo hero)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT coalesce(name, ''), coalesce(pure_name, ''), coalesce(epithet, ''), coalesce(illustrator, ''), id, coalesce(skills, ''),
                coalesce(special_type, ''), coalesce(how_to_get, '') FROM heroes
            WHERE weapon_type = @weaponType AND move_type = @moveType AND coalesce(name, '') NOT LIKE '%(敵)'
            """;
        command.Parameters.AddWithValue("@weaponType", hero.WeaponType);
        command.Parameters.AddWithValue("@moveType", hero.MoveType);
        using var reader = command.ExecuteReader();
        var heroes = new List<RegisteredHero>();
        while (reader.Read())
        {
            if (HeroReferenceData.ContainsPureName(reader.GetString(1), hero.PureName))
                heroes.Add(new RegisteredHero(reader.GetString(0), reader.GetString(2),
                    reader.GetString(3).Split('|', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "")
                {
                    Id = reader.GetInt64(4),
                    Skills = reader.GetString(5),
                    SpecialType = reader.GetString(6),
                    HowToGet = reader.GetString(7),
                });
        }
        return heroes;
    }

    private static string ToDbList(IEnumerable<string> values) => $"|{string.Join('|', values)}|";

    private static List<string> SplitNames(string text) =>
        WithRegex().Split(text).Select(Normalize).Where(x => x != "").ToList();

    // OCRが日本語の文字間に入れる空白だけを取り除き、「Daisuke Izuka」のような空白は残す
    internal static string Normalize(string text) => JapaneseSpaceRegex().Replace(text, "").Trim();

    internal static RectangleF GetBounds(Line line)
    {
        float[] xs = [line.X1, line.X2, line.X3, line.X4];
        float[] ys = [line.Y1, line.Y2, line.Y3, line.Y4];
        return RectangleF.FromLTRB(xs.Min(), ys.Min(), xs.Max(), ys.Max());
    }

    [GeneratedRegex(@"^\s*CV\s*[:：]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex CvRegex();

    [GeneratedRegex(@"^\s*イラスト\s*[:：]\s*")]
    private static partial Regex IllustratorRegex();

    [GeneratedRegex(@"(?:^|\s+)with\s+", RegexOptions.IgnoreCase)]
    private static partial Regex WithRegex();

    [GeneratedRegex(@"(?<=[^\x00-\x7F])\s+(?=[^\x00-\x7F])")]
    private static partial Regex JapaneseSpaceRegex();
}
