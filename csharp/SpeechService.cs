using System.Speech.Synthesis;

namespace JyutPingPopup;

/// <summary>本机粤语语音（SAPI5，culture 为 zh-HK）。</summary>
public sealed record CantoneseVoice(string Name);

/// <summary>
/// 本地 TTS：枚举系统粤语语音、懒加载 SpeechSynthesizer、按需朗读。
/// 语音包属 Windows 组件，不随软件分发；没有 zh-HK 语音时 HasVoice=false，功能自动降级。
/// </summary>
public static class SpeechService
{
    private static readonly object Gate = new();
    private static SpeechSynthesizer? _synth;
    private static IReadOnlyList<CantoneseVoice>? _voices;

    /// <summary>枚举系统里文化标记为 zh-HK 的语音，失败返回空列表。</summary>
    public static IReadOnlyList<CantoneseVoice> GetVoices()
    {
        if (_voices != null) return _voices;
        try
        {
            using var s = new SpeechSynthesizer();
            var list = new List<CantoneseVoice>();
            foreach (var installed in s.GetInstalledVoices())
            {
                if (!installed.Enabled) continue;
                var info = installed.VoiceInfo;
                var culture = info.Culture?.Name ?? "";
                if (!culture.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase)) continue;
                var name = info.Name ?? "";
                list.Add(new CantoneseVoice(name));
            }
            _voices = list;
        }
        catch { _voices = Array.Empty<CantoneseVoice>(); }
        return _voices;
    }

    public static bool HasVoice => GetVoices().Count > 0;

    /// <summary>不区分性别，直接用本机第一台可用的粤语语音。</summary>
    private static CantoneseVoice? PickAuto()
    {
        var voices = GetVoices();
        return voices.Count == 0 ? null : voices[0];
    }

    /// <summary>
    /// 按卡片显示的读音朗读（自动选本机粤语语音）。多音字用 SSML phoneme 强制，
    /// 让语音与注音一致（撈亂读 lou1 lyun6，不是引擎默认的 laau1 lyun6）。
    /// </summary>
    public static bool Speak(string text) => SpeakWith(text, PickAuto());

    private static bool SpeakWith(string text, CantoneseVoice? voice)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (voice == null) return false;

        // 注音 + 拼 SSML 放在锁外：词典首载约 110ms，不占着锁做
        var ssml = BuildSpeechSsml(text);
        try
        {
            lock (Gate)
            {
                _synth ??= new SpeechSynthesizer();
                _synth.SelectVoice(voice.Name);
                _synth.SpeakAsyncCancelAll();   // 连点时取消上一段，不叠加
                if (ssml != null)
                    _synth.SpeakSsmlAsync(ssml);  // 按注音强制读音
                else
                    _synth.SpeakAsync(text);       // 注音失败退回原文
            }
            return true;
        }
        catch
        {
            // SSML 合成抛错（个别引擎不接受 phoneme）时退回原文，保证有声音
            try
            {
                lock (Gate)
                {
                    _synth ??= new SpeechSynthesizer();
                    _synth.SelectVoice(voice.Name);
                    _synth.SpeakAsyncCancelAll();
                    _synth.SpeakAsync(text);
                }
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>把原文注音并拼成朗读用 SSML；无汉字或注音失败时返回 null。</summary>
    internal static string? BuildSpeechSsml(string text)
    {
        try
        {
            var items = Jyutping.Annotate(text);
            if (items.Count == 0) return null;
            return JyutpingPhoneme.BuildSsml(items);
        }
        catch { return null; }
    }

    // 自测观察口：允许注入语音列表，验证选声逻辑不依赖本机是否装了粤语包
    internal static void SetVoicesForTest(IReadOnlyList<CantoneseVoice>? voices) => _voices = voices;
    internal static void ResetForTest() { lock (Gate) { _synth?.Dispose(); _synth = null; } _voices = null; }
    internal static CantoneseVoice? PickAutoForTest() => PickAuto();
}
