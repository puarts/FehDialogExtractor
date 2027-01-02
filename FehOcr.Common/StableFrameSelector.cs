namespace FehOcr.Common;

/// <summary>比較用の縮小画像（Pixels）を添えたキャプチャ画像。Name は保存時のファイル名（拡張子なし）。</summary>
internal sealed record CapturedFrame(byte[] Bytes, byte[] Pixels, string Name)
{
    public ImageSource ToImage() => new(Name + ".png", Bytes);
}

/// <summary>連続するフレームから、しばらく静止していた場面を1枚ずつ選ぶ。</summary>
internal sealed class StableFrameSelector
{
    private CapturedFrame? _candidate;
    private bool _isStable;

    /// <returns>場面が切り替わり、直前の場面を保存すべき場合はそのフレーム。それ以外は null。</returns>
    public CapturedFrame? Add(CapturedFrame current, double threshold, bool fullSampling, int sampleCount)
    {
        if (_candidate != null
            && WebCaptureService.CalculateCorrelation(_candidate.Pixels, current.Pixels, fullSampling, sampleCount) >= threshold)
        {
            _isStable = true;
            return null;
        }
        var completed = Complete();
        _candidate = current;
        return completed;
    }

    /// <summary>最後の場面を確定する。静止していなければ null を返す。</summary>
    public CapturedFrame? Complete()
    {
        var completed = _isStable ? _candidate : null;
        _candidate = null;
        _isStable = false;
        return completed;
    }
}
