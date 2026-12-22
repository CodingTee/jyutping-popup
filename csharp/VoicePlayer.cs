using System.IO;
using System.Windows.Media;

namespace JyutPingPopup;

/// <summary>
/// 真人音节串行播放器：按卡片注音逐音节播放本地录音，缺音节则整句不出声。
/// 连点时推进世代标记，取消上一段未播完的音频，避免叠加。
/// </summary>
public static class VoicePlayer
{
    private static MediaPlayer? _player;
    private static readonly Queue<string> Pending = new();
    private static long _epoch;
    private static long _openEpoch; // 当前 Open 请求的世代，MediaOpened 回来时比对
    private static bool _awaitingOpen; // 已发起 Open，等就绪回调才播
    private static System.Windows.Threading.DispatcherTimer? _openTimer; // MediaOpened 不来时的兜底
    private static bool _playing;

    /// <summary>按原文注音查表播放；缺录音则不出声。</summary>
    public static bool Play(string text)
    {
        var plan = BuildPlan(text);
        if (plan == null)
        {
            Cancel(); // 缺录音：停掉上一段，不出声
            return false;
        }
        if (plan.Count == 0)
        {
            Cancel(); // 空文本：同样停掉上一段
            return false;
        }

        // Cancel 推进世代、清队列；Open 新源会停旧音频，无需硬切断
        Cancel(stopAudio: false);
        long epoch = _epoch;
        string? merged = plan.Count > 1 ? VoiceConcat.Concat(plan, epoch) : null;

        var queue = merged != null
            ? new[] { merged }
            : plan.ToArray();
        EnqueueAt(epoch, queue);
        return true;
    }

    /// <summary>生成播放计划（本地 mp3 路径）；任一读音缺录音返回 null。</summary>
    internal static List<string>? BuildPlan(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<string>();
        List<string> plan;
        try
        {
            var items = Jyutping.Annotate(text);
            plan = new List<string>(items.Count);
            foreach (var it in items)
                // Reading 可能含两个音节（「卅」= saa1 aa6），按音节逐个查录音
                foreach (var syl in it.Reading.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = VoiceBank.GetPath(syl);
                    if (p == null) return null;
                    plan.Add(p);
                }
        }
        catch { return null; }
        return plan;
    }

    private static void EnqueueAt(long epoch, IEnumerable<string> paths)
    {
        // 世代号已由 Play/Cancel 推进；Open 新源会停旧源，无需硬切断
        foreach (var p in paths) Pending.Enqueue(p);
        StartNext(epoch);
    }

    private static void EnsurePlayer()
    {
        if (_player != null) return;
        _player = new MediaPlayer();
        _player.MediaEnded += (_, _) => StartNext(_epoch);
        _player.MediaFailed += (_, _) => { _awaitingOpen = false; StartNext(_epoch); }; // 解码失败也要继续链条
        // 解码器就绪后再播：立刻 Play 会在起播点漏出瞬态噪音
        _player.MediaOpened += (_, _) => PlayWhenReady(_epoch);
        // 兜底：解码器不发 MediaOpened 时也要播，否则整句无声
        _openTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _openTimer.Tick += (_, _) => PlayWhenReady(_epoch);
    }

    private static void PlayWhenReady(long epoch)
    {
        _openTimer?.Stop();
        if (!_awaitingOpen || _openEpoch != epoch || epoch != _epoch) return;
        _awaitingOpen = false;
        try { _player!.Play(); }
        catch { StartNext(_epoch); }
    }

    private static void StartNext(long epoch)
    {
        if (epoch != _epoch) return; // 世代已推进：连点取消了这一段
        while (Pending.Count > 0)
        {
            var path = Pending.Dequeue();
            try
            {
                EnsurePlayer();
                // Open 会自行停掉当前源，这里再 Stop 会产生硬切断 click
                _awaitingOpen = true;
                _openEpoch = epoch;
                _player!.Open(new Uri(path)); // 就绪后由 MediaOpened 回调触发 Play
                _openTimer?.Stop();
                _openTimer?.Start();
                _playing = true;
                return;
            }
            catch { /* 坏文件：跳过，继续下一个 */ }
        }
        // 队列播完让播放器自然停住，Stop 会漏出结束瞬态
        _playing = false;
    }

    /// <summary>取消当前播放与队列（连点/关闭时用）。</summary>
    public static void Cancel(bool stopAudio = true)
    {
        System.Threading.Interlocked.Increment(ref _epoch);
        Pending.Clear();
        _awaitingOpen = false;
        _openTimer?.Stop();
        if (stopAudio && _player != null)
        {
            try { _player.Stop(); } catch { /* 播放器未就绪 */ }
        }
        _playing = false;
    }

    // 自测观察口
    internal static bool IsPlayingForTest => _playing;
    internal static int PendingCountForTest => Pending.Count;
    internal static void ResetForTest() => Cancel();
}
