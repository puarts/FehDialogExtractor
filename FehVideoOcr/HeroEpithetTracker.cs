namespace FehVideoOcr;

/// <summary>画像を表示順に受け取り、直前に表示された英雄の種類と二つ名をキャラクター紹介画像に結び付ける。</summary>
internal sealed class HeroEpithetTracker
{
    // 二つ名と紹介画像の間に入る、切り替わり途中の画像の枚数。これより離れていれば別の英雄の二つ名とみなす
    private const int MaxGap = 2;

    // 種類と二つ名の間には、白く光る画像なども入る
    private const int MaxGapAfterKind = 4;

    private readonly List<string> _candidates = [];
    private string? _pureName;
    private int _gap;

    private string _kind = "";

    /// <summary>超英雄の動画かどうか。超英雄の中の魔器英雄なども true になる。</summary>
    public bool IsSeasonalHero { get; private set; }

    /// <summary>「新英雄 参戦!」と表示された動画かどうか。超英雄と同じく、動画の最初に1回だけ表示される。</summary>
    public bool IsNewHero { get; private set; }

    /// <param name="kind">「魔器英雄 参戦!」などの画像から読み取った種類</param>
    public void AddKindImage(string kind)
    {
        Clear();
        if (kind is HeroKindReader.SeasonalHero or HeroKindReader.NewHero)
        {
            IsSeasonalHero = kind == HeroKindReader.SeasonalHero;
            IsNewHero = !IsSeasonalHero;
            return;
        }
        _kind = kind;
    }

    /// <param name="epithetCandidates">紹介画像ではない画像から読み取った二つ名の候補</param>
    public void AddOtherImage(IReadOnlyList<string> epithetCandidates)
    {
        if (epithetCandidates.Count == 0)
        {
            if (++_gap > (_kind != "" && _candidates.Count == 0 && _pureName is null ? MaxGapAfterKind : MaxGap))
                Clear();
            return;
        }
        // 紹介画像を挟んだ後の二つ名は、次の英雄のもの
        if (_pureName != null)
            Clear();
        _gap = 0;
        _candidates.AddRange(epithetCandidates);
    }

    /// <summary>二つ名を返す。同じ英雄の紹介画像が続く場合は同じものを返し、分からない場合は空文字を返す。</summary>
    public string GetEpithet(string pureName)
    {
        LinkHero(pureName);
        return HeroEpithetReader.Vote(_candidates);
    }

    /// <summary>「魔器」などの種類を返す。表示されなかった場合は空。</summary>
    public string GetKind(string pureName)
    {
        LinkHero(pureName);
        return _kind;
    }

    private void LinkHero(string pureName)
    {
        if (_pureName != null && _pureName != pureName)
            Clear();
        _pureName = pureName;
        _gap = 0;
    }

    private void Clear()
    {
        _candidates.Clear();
        _kind = "";
        _pureName = null;
        _gap = 0;
    }
}
