namespace JyutPingPopup;

/// <summary>
/// 朗读入口：真人音节库随软件分发，按卡片注音逐音节播放，不依赖系统语音包。
/// </summary>
public static class SpeechService
{
    /// <summary>发音能力：真人音节库是否可用。</summary>
    public static bool HasVoice => VoiceBank.IsAvailable;

    /// <summary>朗读入口：查表播放真人录音，缺录音则不出声。</summary>
    public static bool Speak(string text) => VoicePlayer.Play(text);
}
