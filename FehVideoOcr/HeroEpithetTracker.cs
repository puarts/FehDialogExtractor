namespace FehVideoOcr;

/// <summary>画像を表示順に受け取り、直前に表示された二つ名をキャラクター紹介画像に結び付ける。</summary>
internal sealed class HeroEpithetTracker
{
    // 二つ名と紹介画像の間に入る、切り替わり途中の画像の枚数。これより離れていれば別の英雄の二つ名とみなす
    private const int MaxGap = 2;

    private readonly List<string> _candidates = [];
    private string? _pureName;
    private int _gap;

    /// <param name="epithetCandidates">紹介画像ではない画像から読み取った二つ名の候補</param>
    public void AddOtherImage(IReadOnlyList<string> epithetCandidates)
    {
        if (epithetCandidates.Count == 0)
        {
            if (++_gap > MaxGap)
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
        if (_pureName != null && _pureName != pureName)
            Clear();
        _pureName = pureName;
        _gap = 0;
        return HeroEpithetReader.Vote(_candidates);
    }

    private void Clear()
    {
        _candidates.Clear();
        _pureName = null;
        _gap = 0;
    }
}
