using System.Drawing;
using System.Text.RegularExpressions;
using SnippingToolOcr;

namespace FehVideoOcr;

/// <summary>
/// 特殊な英雄の二つ名の前に、画面の中央に大きく表示される「魔器英雄 参戦!」などの種類を読み取る。
/// 「参戦」は遅れて表示されるので、種類だけの画像でも読み取る。
/// </summary>
internal static partial class HeroKindReader
{
    /// <summary>超英雄。ほかの種類と違い、動画の最初に1回だけ表示され、その動画の英雄全員に当てはまる。</summary>
    public const string SeasonalHero = "超";

    /// <summary>特殊な種類ではない新しい英雄。超英雄と同じく、動画の最初に1回だけ表示される。</summary>
    public const string NewHero = "新";

    private static readonly string[] s_kinds =
        ["魔器", "響心", "お供", "つながり", "紋章士", "開花", "双界", "比翼", "救世", "伝承", "神階", SeasonalHero, NewHero];

    /// <returns>「魔器」など。種類の画像でない場合は空。</returns>
    public static string Read(IReadOnlyList<Line> lines, Size imageSize)
    {
        foreach (var line in lines)
        {
            var bounds = HeroInfoExtractor.GetBounds(line);
            var centerX = (bounds.Left + bounds.Right) / 2 / imageSize.Width;
            var centerY = (bounds.Top + bounds.Bottom) / 2 / imageSize.Height;
            // 「11人の英雄たちが」などの説明や、最後の画面の「超英雄登場!」はこれより小さい
            if (bounds.Height > imageSize.Height * 0.07f && centerX is > 0.35f and < 0.65f && centerY is > 0.35f and < 0.55f
                && Parse(line.Text) is { Length: > 0 } kind)
                return kind;
        }
        return "";
    }

    /// <summary>
    /// 比翼英雄と双界英雄には「○○英雄 参戦!」が表示されず、紹介画像の後に「比翼スキル」「双界スキル」の説明が表示される。
    /// </summary>
    /// <returns>「比翼」または「双界」。説明の画像でない場合は空。</returns>
    public static string ReadDuoSkill(IReadOnlyList<Line> lines) => lines
        .Select(x => DuoSkillRegex().Match(SpaceRegex().Replace(x.Text, "")))
        .FirstOrDefault(x => x.Success)?.Groups["kind"].Value ?? "";

    internal static string Parse(string text)
    {
        var match = KindRegex().Match(SpaceRegex().Replace(text, ""));
        if (!match.Success)
            return "";
        var kind = match.Groups["kind"].Value;
        if (s_kinds.Contains(kind))
            return kind;
        // 「紋章上英雄」のような1文字の読み間違いを直す
        var similar = s_kinds.Where(x => x.Length >= 2 && x.Length == kind.Length && HeroReferenceData.GetEditDistance(x, kind) == 1).ToList();
        return similar.Count == 1 ? similar[0] : "";
    }

    [GeneratedRegex(@"^(?<kind>.{1,4})英雄(参戦)?[!！]?$")]
    private static partial Regex KindRegex();

    // 先頭のアイコンは1～2文字に読まれることがある
    [GeneratedRegex(@"^.{0,2}(?<kind>比翼|双界)スキル.{0,2}$")]
    private static partial Regex DuoSkillRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();
}
