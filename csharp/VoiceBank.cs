using System.IO;

namespace JyutPingPopup;

/// <summary>
/// 真人粤拼音节库：data/voice/&lt;jyutping&gt;.mp3，随软件分发，不依赖系统语音包。
/// 录音来自《粵音資料集叢》(CC BY 4.0)，详见 THIRD_PARTY_NOTICES.md。
/// </summary>
public static class VoiceBank
{
    public static string VoiceDir { get; set; } =
        Path.Combine(AppContext.BaseDirectory, "data", "voice");

    // 枚举目录只需一次；首次访问约几毫秒（2400+ 文件）
    private static readonly Lazy<bool> DirReady = new(() =>
    {
        try { return Directory.Exists(VoiceDir) && (Directory.EnumerateFiles(VoiceDir, "*.mp3").Any() || Directory.EnumerateFiles(VoiceDir, "*.wav").Any()); }
        catch { return false; }
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static bool? _availableOverride; // 自测注入

    /// <summary>本地音节库是否可用。</summary>
    public static bool IsAvailable => _availableOverride ?? DirReady.Value;

    /// <summary>该读音有没有真人录音（如 aap3）。</summary>
    public static bool HasSyllable(string reading)
    {
        if (_availableOverride == false) return false;
        if (string.IsNullOrEmpty(reading)) return false;
        try { return FindPath(reading) != null; }
        catch { return false; }
    }

    private static string? FindPath(string reading)
    {
        var wav = Path.Combine(VoiceDir, reading + ".wav");
        if (File.Exists(wav)) return wav;
        var mp3 = Path.Combine(VoiceDir, reading + ".mp3");
        return File.Exists(mp3) ? mp3 : null;
    }

    /// <summary>读音对应的录音路径；无录音返回 null。</summary>
    public static string? GetPath(string reading) =>
        _availableOverride == false ? null : FindPath(reading);

    // 自测观察口
    internal static void SetAvailableForTest(bool? v) => _availableOverride = v;
}
