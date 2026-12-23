using System.IO;
using System.Windows.Threading;

namespace JyutPingPopup;

/// <summary>
/// 连播压力自测：在 UI 线程连续触发多次拼接朗读，验证切换不卡死。
/// 卡死时进程不会写出 DONE，外部超时即可判定失败。
/// </summary>
internal static class SelfTestConcatPlay
{
    private const int Rounds = 8;
    private static int _done;
    private static DispatcherTimer? _timer;
    private static string? _outPath;

    internal static void Run()
    {
        _outPath = Path.Combine(AppContext.BaseDirectory, "selftest_concatplay.txt");
        File.WriteAllText(_outPath, "start rounds=" + Rounds + "\n");
        VoiceBank.VoiceDir = Path.Combine(AppContext.BaseDirectory, "data", "voice");
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _timer.Tick += Tick;
        _timer.Start();
    }

    private static void Tick(object? sender, System.EventArgs e)
    {
        _done++;
        bool ok = VoicePlayer.Play("恐怖");
        File.AppendAllText(_outPath!, $"round {_done} play={ok} tracked={VoiceConcat.TrackedCountForTest}\n");
        if (_done >= Rounds)
        {
            _timer?.Stop();
            VoicePlayer.Cancel();
            File.AppendAllText(_outPath!, $"DONE rounds={_done} tracked={VoiceConcat.TrackedCountForTest}\n");
            System.Windows.Application.Current.Shutdown();
        }
    }
}
