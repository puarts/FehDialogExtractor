using System.IO;
using FehDialogExtractor.Sevices;

using FehOcr.Common;
namespace FehVideoOcr;

/// <summary>登録結果。Messages は、読み間違いの可能性など利用者に確認してほしい点で、DBには書き込まない。</summary>
public sealed record RegistrationResult(
    IReadOnlyList<string> Details, IReadOnlyList<string> Messages, int AddedHeroCount, int FilledHeroCount, int AddedSkillCount);

/// <summary>表示順に並んだ画像から英雄とスキルを読み取り、英雄DBとスキルDBの両方に登録する。</summary>
public static class HeroSkillRegistrar
{
    /// <param name="images">表示順に並んだ画像</param>
    /// <param name="heroDbPath">heroes テーブルのあるDB。同じフォルダのDBを読み間違いの補正に使う</param>
    /// <param name="skillDbPath">skills テーブルのあるDB。null の場合、スキルは英雄DBだけに登録する</param>
    public static RegistrationResult Register(
        IEnumerable<ImageSource> images, string heroDbPath, string? skillDbPath, Action<string> log)
    {
        var details = new List<string>();
        var messages = new List<string>();
        int addedHeroCount = 0, filledHeroCount = 0, addedSkillCount = 0;

        var directory = Path.GetDirectoryName(Path.GetFullPath(heroDbPath))!;
        foreach (var name in new[] { HeroReferenceData.StaffFileName, HeroReferenceData.OriginalHeroesFileName })
        {
            if (!File.Exists(Path.Combine(directory, name)))
                messages.Add($"{name} が英雄DBと同じフォルダにないため、これを使った補正はしていません");
        }
        using var classifier = new HeroIconClassifier();
        var referenceData = HeroReferenceData.Load(directory, skillDbPath);

        foreach (var scene in HeroInfoExtractor.ExtractHeroInfos(images, classifier, referenceData))
        {
            log($"処理しました: {string.Join("、", scene.ImageNames.Select(Path.GetFileName))}");
            if (scene.Hero is null && scene.Skills.Count == 0)
                continue;

            var hero = scene.Hero;
            RegisteredHero? registered = null;
            IReadOnlyList<RegisteredHero> sameTypeHeroes = [];
            if (hero != null)
                (registered, sameTypeHeroes) = HeroInfoExtractor.FindRegisteredHero(hero, heroDbPath);

            // 登録済みの英雄なら、確認済みの名前が skills 列に入っている
            var skills = scene.Skills.Select(x => UseRegisteredName(x, registered)).ToList();
            var title = hero?.Name ?? $"英雄不明（{string.Join("、", scene.ImageNames.Select(Path.GetFileName))}）";
            var notes = skills.Where(x => x.Note != "").Select(x => $"スキル: {x.Note}").ToList();
            var addedSkills = skillDbPath is null ? [] : AddSkills(skills, skillDbPath, referenceData, notes);
            addedSkillCount += addedSkills.Count;

            string status;
            if (hero is null)
            {
                status = "紹介画像を読み取れなかったため、スキルだけを処理しました";
                notes.Add("スキル: どの英雄のスキルか分からないため、英雄DBには登録していません");
            }
            else
            {
                hero = hero with { Skills = skills.Select(x => x.Name).ToList() };
                notes.InsertRange(0, hero.Notes);
                // 全種類のスキルを持つとは限らないので、足りない種類があっても知らせない
                if (skills.Count == 0)
                    notes.Add("スキル: 「習得可能スキル」の画像が見つかりませんでした");
                if (hero.Origins.Count == 0)
                {
                    hero = hero with { Origins = HeroInfoExtractor.EstimateOriginsFromSqlite3Db(hero, heroDbPath) };
                    notes.Add(hero.Origins.Count == 0 ? "出典: 判定できませんでした" : "出典: 登録済みの同名・同CVの英雄から推定しました");
                }
                if (hero.Epithet == "")
                    notes.Add("二つ名: 直前の画像から読み取れませんでした（登録済みかどうかはイラストレーターで判定）");

                if (hero.Kind is "伝承" or "神階" or "救世" && hero.Season == "")
                    notes.Add($"シーズン: {hero.Kind}英雄ですが、シーズンのアイコンを判定できませんでした（special_type は空）");
                if (hero.Kind is "双界" or "比翼")
                    notes.Add($"名前: {hero.Kind}英雄の2人目の名前は画像に表示されないため、pure_name は1人目だけです");

                if (hero.WeaponType == "" || hero.MoveType == "")
                {
                    status = "未登録（武器種・移動タイプのアイコンを判定できませんでした）";
                    notes.Add(status);
                }
                else if (!hero.IsNameReliable)
                {
                    status = "未登録（名前を確実に読み取れませんでした）";
                    notes.Add(status);
                }
                else if (HeroInfoExtractor.AddHeroToSqlite3Db(hero, heroDbPath))
                {
                    status = "登録";
                    addedHeroCount++;
                    // 二つ名が違えば別バージョンなので、読み間違いによる重複が心配な場合だけ知らせる
                    if (sameTypeHeroes.Count > 0 && (hero.Epithet == "" || sameTypeHeroes.Any(x => HeroInfoExtractor.HasSameIllustrator(x, hero))))
                        notes.Add($"重複の確認: 名前・武器種・移動タイプが同じ英雄がいます（{string.Join("、", sameTypeHeroes.Select(x => $"{x.Name}「{x.Epithet}」"))}）");
                }
                else
                {
                    var filled = HeroInfoExtractor.FillKindInSqlite3Db(hero, heroDbPath).ToList();
                    if (HeroInfoExtractor.FillSkillsInSqlite3Db(hero, heroDbPath))
                        filled.Add("skills");
                    if (filled.Count > 0)
                        filledHeroCount++;
                    status = filled.Count > 0
                        ? $"登録済み（{registered?.Name}）の空だった列を追記（{string.Join("、", filled)}）"
                        : $"登録済みのためスキップ（{registered?.Name}）";
                    if (registered != null && hero.SpecialType != "" && registered.SpecialType != "" && !registered.SpecialType.Contains($"|{hero.SpecialType}|"))
                        notes.Add($"種類: 「{hero.SpecialType}」と読み取りましたが、登録済みの special_type は「{registered.SpecialType}」です");
                    if (registered != null && hero.HowToGet != "" && registered.HowToGet != "" && registered.HowToGet != hero.HowToGet)
                        notes.Add($"入手方法: 「{hero.HowToGet}」と判定しましたが、登録済みの how_to_get は「{registered.HowToGet}」です");
                    if (registered is { Skills: not "" } && HeroInfoExtractor.GetUnregisteredSkills(hero, registered) is { Count: > 0 } unregistered)
                        notes.Add($"スキル: 登録済みの内容にないもの（{string.Join("、", unregistered)}）");
                }
                if (registered != null && hero.Epithet != "" && registered.Epithet != hero.Epithet)
                    notes.Add($"二つ名: 「{hero.Epithet}」と読み取りましたが、登録済みの表記は「{registered.Epithet}」です");
            }

            log($"{title}: {status}");
            messages.AddRange(notes.Select(x => $"{title}: {x}"));
            details.Add(string.Join(Environment.NewLine, GetDetails(title, status, scene.ImageNames, hero, skills, addedSkills)));
        }
        return new RegistrationResult(details, messages, addedHeroCount, filledHeroCount, addedSkillCount);
    }

    private static HeroSkill UseRegisteredName(HeroSkill skill, RegisteredHero? registered)
    {
        if (skill.IsKnown || registered is null)
            return skill;
        var name = registered.Skills.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(x => HeroReferenceData.NormalizeSkillName(x) == HeroReferenceData.NormalizeSkillName(skill.Name));
        return name is null ? skill : skill with { Name = SkillName.Normalize(name), Note = "" };
    }

    /// <summary>スキルDBにないスキルを登録し、その名前を返す。</summary>
    private static List<string> AddSkills(
        IReadOnlyList<HeroSkill> skills, string skillDbPath, HeroReferenceData referenceData, List<string> notes)
    {
        var added = new List<string>();
        var screens = new Dictionary<ImageSource, IList<SkillInfo>>();
        foreach (var skill in skills.Where(x => !x.IsKnown))
        {
            // 説明文の読み取りは時間がかかるので、新しいスキルがある画像だけを調べる
            var image = skill.Image!;
            if (!screens.TryGetValue(image, out var infos))
                screens[image] = infos = SkillInfoExtractor.ExtractSKillInfos(image);
            var info = FindSkillInfo(infos, skill);
            // 短い説明文は説明文とみなされないことがあるので、名前の下の行から補う
            info ??= new SkillInfo(description: SkillInfoExtractor.GetDescription(skill.DescriptionLines, image));
            info = info with { name = skill.Name, type = skill.Type };
            if (info.type == "奥義" && info.count < 0)
                info = info with { count = skill.Count };

            if (info.description == "")
                notes.Add($"スキル: 「{skill.Name}」の説明文を読み取れませんでした");
            if (skill.Type == "武器" && info.might < 0)
                notes.Add($"スキル: 「{skill.Name}」の威力を読み取れませんでした");
            if (skill.Type == "奥義" && info.count < 0)
                notes.Add($"スキル: 「{skill.Name}」の奥義カウントを読み取れませんでした");

            SkillInfoExtractor.AddSkillRowsToSqlite3Db([info], skillDbPath);
            referenceData.AddSkill(skill.Name, skill.Type);
            added.Add(skill.Name);
        }
        return added;
    }

    /// <summary>説明文などを読み取った結果から、同じスキルを探す。名前は読み取り方が違うため、少し異なることがある。</summary>
    internal static SkillInfo? FindSkillInfo(IEnumerable<SkillInfo> infos, HeroSkill skill)
    {
        var name = HeroReferenceData.NormalizeSkillName(skill.Name);
        var candidates = infos.Select(x => (Info: x, Name: HeroReferenceData.NormalizeSkillName(x.name))).ToList();
        return candidates.FirstOrDefault(x => x.Name == name).Info
            ?? candidates.FirstOrDefault(x => x.Name.EndsWith(name) || (x.Name.Length > 1 && HeroInfoExtractor.IsSimilarText(x.Name, name))).Info
            // 同じ種類のスキルは、1つの画面に1つしか表示されない
            ?? candidates.Where(x => x.Info.type == skill.Type).Select(x => x.Info).ToList() switch { [var only] => only, _ => null };
    }

    private static IEnumerable<string> GetDetails(string title, string status, IReadOnlyList<string> imageNames,
        HeroInfo? hero, IReadOnlyList<HeroSkill> skills, IReadOnlyList<string> addedSkills)
    {
        yield return $"{title}: {status}";
        yield return $"画像: {string.Join("、", imageNames.Select(Path.GetFileName))}";
        if (hero != null)
        {
            yield return $"二つ名: {hero.Epithet}";
            yield return $"種類: {hero.Kind}{(hero.IsSeasonalHero ? "（超英雄）" : "")}";
            yield return $"シーズン: {hero.Season}";
            yield return $"入手方法: {hero.HowToGet}";
            yield return $"出典: {string.Join("、", hero.Origins)}";
            yield return $"属性: {hero.Color}";
            yield return $"武器種: {hero.WeaponType}";
            yield return $"移動タイプ: {hero.MoveType}";
            yield return $"CV: {string.Join("、", hero.Cvs)}";
            yield return $"イラスト: {string.Join("、", hero.Illustrators)}";
        }
        yield return $"スキル: {string.Join("、", skills.Select(x => x.Name))}";
        if (addedSkills.Count > 0)
            yield return $"スキルDBに追加: {string.Join("、", addedSkills)}";
    }
}
