using System.Drawing;
using System.Text.RegularExpressions;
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

    /// <summary>原作タイトル。判定できなかった場合は空。</summary>
    public IReadOnlyList<string> Origins { get; init; } = [];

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

/// <summary>登録済みの英雄。Illustrator は1人目だけを入れる。</summary>
public sealed record RegisteredHero(string Name, string Epithet, string Illustrator);

public static partial class HeroInfoExtractor
{
    private const double IconScoreThreshold = 0.7;

    /// <summary>キャラクター紹介画像でない場合は null を返す。</summary>
    /// <param name="referenceData">指定した場合、登録済みの名前を使ってOCR結果を補正する</param>
    public static HeroInfo? ExtractHeroInfo(
        string imagePath, HeroIconClassifier classifier, HeroReferenceData? referenceData = null)
    {
        var ocr = new Ocr();
        if (!ocr.IsAvailable)
            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

        return ExtractHeroInfo(imagePath, ocr.ConvertToText(imagePath), ocr, classifier, referenceData);
    }

    /// <summary>
    /// 表示順に並んだ画像から英雄を抽出する。二つ名は紹介画像に載らないため、その直前の画像から読み取る。
    /// 紹介画像でない画像の Hero は null になる。
    /// </summary>
    public static IEnumerable<(string Path, HeroInfo? Hero)> ExtractHeroInfos(
        IEnumerable<string> imagePaths, HeroIconClassifier classifier, HeroReferenceData? referenceData = null)
    {
        var ocr = new Ocr();
        if (!ocr.IsAvailable)
            throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

        var tracker = new HeroEpithetTracker();
        foreach (var path in imagePaths)
        {
            var lines = ocr.ConvertToText(path);
            var hero = ExtractHeroInfo(path, lines, ocr, classifier, referenceData);
            if (hero is null)
                tracker.AddOtherImage(HeroEpithetReader.Read(path, lines, ocr));
            else
                hero = hero with { Epithet = tracker.GetEpithet(hero.PureName) };
            yield return (path, hero);
        }
    }

    private static HeroInfo? ExtractHeroInfo(
        string imagePath, IReadOnlyList<Line> lines, Ocr ocr, HeroIconClassifier classifier, HeroReferenceData? referenceData)
    {
        if (ParseLines(lines) is not var (hero, nameBounds))
            return null;

        var (weapon, move) = classifier.Classify(imagePath, nameBounds);
        Console.WriteLine($"{hero.PureName}: {weapon}, {move}");
        hero = hero with
        {
            WeaponType = weapon.Score >= IconScoreThreshold ? weapon.Type : "",
            MoveType = move.Score >= IconScoreThreshold ? move.Type : "",
            Origins = HeroOriginDetector.Detect(
                imagePath, lines, nameBounds, ocr, referenceData?.GetOrigins(hero.PureName) ?? []),
        };
        return referenceData?.Correct(hero) ?? hero;
    }

    /// <summary>OCR結果から名前・CV・イラストレーターを取り出す。揃わない場合は null を返す。</summary>
    internal static (HeroInfo Hero, RectangleF NameBounds)? ParseLines(IReadOnlyList<Line> lines)
    {
        var cvLine = lines.FirstOrDefault(x => CvRegex().IsMatch(x.Text));
        var illustratorLine = lines.FirstOrDefault(x => IllustratorRegex().IsMatch(x.Text));
        if (cvLine is null || illustratorLine is null)
            return null;

        // 名前はCVのすぐ上に、CVより大きな文字で表示される
        var cvBounds = GetBounds(cvLine);
        var nameLine = lines
            .Where(x => GetBounds(x) is var bounds
                && bounds.Bottom <= cvBounds.Top
                && bounds.Height > cvBounds.Height * 1.2f
                && !string.IsNullOrWhiteSpace(x.Text))
            .MaxBy(x => GetBounds(x).Bottom);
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
    /// 画像には「浴衣」などを含む正式な名前がないため、name には認識した名前を仮に入れる。
    /// </summary>
    public static bool AddHeroToSqlite3Db(HeroInfo hero, string dbPath)
    {
        if (hero.WeaponType == "" || hero.MoveType == "")
            throw new ArgumentException($"武器種または移動タイプが未判定です: {hero.PureName}", nameof(hero));

        using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadWrite");
        connection.Open();
        if (FindSameHero(ReadSameTypeHeroes(connection, hero), hero) != null)
            return false;

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO heroes (name, pure_name, epithet, illustrator, cv, weapon_type, move_type, type, origin)
            VALUES (@name, @pureName, @epithet, @illustrator, @cv, @weaponType, @moveType, @type, @origin)
            """;
        command.Parameters.AddWithValue("@name", hero.PureName);
        command.Parameters.AddWithValue("@pureName", ToDbList([hero.PureName]));
        command.Parameters.AddWithValue("@epithet", hero.Epithet == "" ? DBNull.Value : hero.Epithet);
        command.Parameters.AddWithValue("@illustrator", ToDbList(hero.Illustrators));
        command.Parameters.AddWithValue("@cv", ToDbList(hero.Cvs));
        command.Parameters.AddWithValue("@weaponType", hero.WeaponType);
        command.Parameters.AddWithValue("@moveType", hero.MoveType);
        command.Parameters.AddWithValue("@type", hero.Color);
        command.Parameters.AddWithValue("@origin", string.Join('|', hero.Origins));
        return command.ExecuteNonQuery() > 0;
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
                && (x.Epithet == "" || IsSimilarEpithet(NormalizeEpithet(x.Epithet), epithet)));
    }

    // 2人目以降は後から追加された神装のイラストレーターで、紹介画像には載らないため、1人目だけを比べる
    private static bool HasSameIllustrator(RegisteredHero registered, HeroInfo hero) =>
        HeroReferenceData.NormalizeText(registered.Illustrator) == HeroReferenceData.NormalizeText(hero.Illustrators[0]);

    // 読み間違えても多くの文字は合うので、半分以上が一致すれば同じとみなす
    private static bool IsSimilarEpithet(string a, string b) =>
        HeroReferenceData.GetEditDistance(a, b) * 2 <= Math.Min(a.Length, b.Length);

    private static string NormalizeEpithet(string epithet) =>
        string.Concat(HeroReferenceData.NormalizeText(epithet).Where(char.IsLetterOrDigit));

    // 敵専用の「○○(敵)」は、後から味方として実装された英雄と二つ名まで同じことがあるので除く
    private static List<RegisteredHero> ReadSameTypeHeroes(SqliteConnection connection, HeroInfo hero)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT coalesce(name, ''), coalesce(pure_name, ''), coalesce(epithet, ''), coalesce(illustrator, '') FROM heroes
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
                    reader.GetString(3).Split('|', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? ""));
        }
        return heroes;
    }

    private static string ToDbList(IEnumerable<string> values) => $"|{string.Join('|', values)}|";

    private static List<string> SplitNames(string text) =>
        WithRegex().Split(text).Select(Normalize).Where(x => x != "").ToList();

    // OCRが日本語の文字間に入れる空白だけを取り除き、「Daisuke Izuka」のような空白は残す
    private static string Normalize(string text) => JapaneseSpaceRegex().Replace(text, "").Trim();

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
