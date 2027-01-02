namespace FehVideoOcr;

/// <summary>スキル名の表記を、スキルDBと英雄DBで揃える。</summary>
internal static class SkillName
{
    /// <summary>中点は全角の「・」、「＋」「！」などの記号は半角に揃え、OCRで混ざる異体字を直す。</summary>
    public static string Normalize(string name) => string.Concat(name.Trim().Select(x => x switch
    {
        '·' or '･' or '•' or '‧' => '・',
        ',' or '，' or '､' => '、',
        '擊' => '撃',
        '奧' => '奥',
        '～' => x,
        // 全角のASCII記号と英数字（！～）
        >= '！' and <= '～' => (char)(x - '！' + '!'),
        _ => x,
    }));
}
