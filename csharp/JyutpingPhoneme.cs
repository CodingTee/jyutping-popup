using System.Text;

namespace JyutPingPopup;

/// <summary>
/// 把注音结果转成 SSML phoneme，让 TTS 念出卡片显示的读音，而不是引擎自己的词典首选。
/// 背景：引擎对多音字有自己的首选（撈 -> laau1），与词表消歧结果（撈亂 -> lou1）不一致。
/// 实测 SAPI5 的 ipa phoneme 接受粤拼拼写（645/645 音节），带组合记号才生效。
/// </summary>
public static class JyutpingPhoneme
{
    // 声调 -> 组合记号（实测两个 zh-HK 语音的 F0 轮廓一致）
    // 调1=55高平, 调3=33中平, 调6=22低平 精确；调2/5 都是升调、记号频谱相同，取其一；
    // 调4=21低降无精确记号，降级到 grave（22低平，距调4 最近）。
    private const string Tone1 = "\u0304"; // macron ¯
    private const string Tone2 = "\u030B"; // double acute ˊ
    private const string Tone3 = "\u0301"; // acute ´
    private const string Tone4 = "\u0300"; // grave `（降级，低平代低降）
    private const string Tone5 = "\u030F"; // double grave ˋ
    private const string Tone6 = "\u0300"; // grave `

    /// <summary>粤拼读音（如 lou1）转 phoneme 的 IPA 拼写（如 lou + U+0304）。</summary>
    public static string ToPhoneme(string reading)
    {
        if (string.IsNullOrEmpty(reading)) return "";
        var tone = reading.Length > 0 && char.IsDigit(reading[^1]) ? reading[^1] : '\0';
        var baseSyl = tone != '\0' ? reading[..^1] : reading;
        var mark = tone switch
        {
            '1' => Tone1, '2' => Tone2, '3' => Tone3,
            '4' => Tone4, '5' => Tone5, '6' => Tone6,
            _ => "",
        };
        return baseSyl + mark;
    }

    /// <summary>该字是否需要强制读音：词表消歧读音与单字表首选不同，引擎会念错。</summary>
    public static bool NeedsForce(JyutItem item)
    {
        if (item == null || string.IsNullOrEmpty(item.Reading)) return false;
        if (item.All.Count == 0) return false;
        return !string.Equals(item.Reading, item.All[0], StringComparison.Ordinal);
    }

    /// <summary>转义 SSML 文本节点（选中原文可能含 &amp; &lt; 等）。</summary>
    private static string Escape(string s) => s
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
        .Replace("\"", "&quot;").Replace("'", "&apos;");

    /// <summary>一个注音项转 SSML 片段：需强制则用 phoneme，否则原样输出。</summary>
    public static string ToSsml(JyutItem item)
    {
        var ch = Escape(item.Char);
        if (!NeedsForce(item)) return ch;
        var ph = Escape(ToPhoneme(item.Reading));
        return $"<phoneme alphabet=\"ipa\" ph=\"{ph}\">{ch}</phoneme>";
    }

    /// <summary>整句注音结果转完整 SSML 文档。</summary>
    public static string BuildSsml(IReadOnlyList<JyutItem> items)
    {
        var sb = new StringBuilder();
        sb.Append("<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"zh-HK\">");
        foreach (var item in items) sb.Append(ToSsml(item));
        sb.Append("</speak>");
        return sb.ToString();
    }

    /// <summary>整句强制读音片段数（自测/诊断用）。</summary>
    public static int ForceCount(IReadOnlyList<JyutItem> items) => items.Count(NeedsForce);
}
