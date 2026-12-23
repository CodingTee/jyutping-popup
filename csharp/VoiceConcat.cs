using System.IO;
using NAudio.Wave;

namespace JyutPingPopup;

/// <summary>
/// 把多个音节拼成一条临时 WAV：裁掉各自尾静音，字间留固定间隔，整句末尾留防吞尾静音。
/// 播放链仍交给 MediaPlayer，只是从多次 Open 变成一次。
/// </summary>
internal static class VoiceConcat
{
    internal const int GapMs = 40;   // 字间停顿
    internal const int TailMs = 150; // 整句末尾防 MediaPlayer 吞尾

    // 只记录路径与创建时的播放世代。运行期按世代清理旧文件，但保留最近两代：
    // MediaPlayer 可能仍持有句柄，删正在播/刚播完的文件会让 Open 挂起。
    private static readonly List<(string Path, long Epoch)> Created = new();
    private static readonly object CreatedLock = new();
    private const int KeepGenerations = 2;

    /// <summary>拼接音节路径为一条临时 WAV；失败返回 null（调用方回退逐音节）。</summary>
    internal static string? Concat(IReadOnlyList<string> paths, long epoch)
    {
        if (paths.Count == 0) return null;
        string? outPath = null;
        try
        {
            var pcm = new List<byte>();
            byte[] buf = new byte[8192];
            int sr = 0, bps = 0;
            bool first = true;

            foreach (var path in paths)
            {
                using var reader = new Mp3FileReader(path);
                var wf = reader.WaveFormat;
                if (wf.Channels != 1 || wf.BitsPerSample != 16)
                    return null; // 格式不符，交给逐音节播放
                var curSr = wf.SampleRate;
                var curBps = wf.BitsPerSample / 8 * wf.Channels;
                if (first) { sr = curSr; bps = curBps; }
                else if (curSr != sr || curBps != bps)
                    return null; // 混采样率拼接会变速变调，交给逐音节播放

                using var pcmStream = WaveFormatConversionStream.CreatePcmStream(reader);
                using var ms = new MemoryStream();
                int r;
                while ((r = pcmStream.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, r);
                byte[] data = ms.ToArray();

                // 裁掉解码数据尾部静音，只保留波形 + 5ms
                int activeEnd = LastActive(data, bps, sr);
                if (activeEnd <= 0) return null;
                int keep = activeEnd + 5 * sr / 1000 * bps;
                if (keep > data.Length) keep = data.Length;

                if (!first) AddSilence(pcm, sr, bps, GapMs);
                for (int i = 0; i < keep; i++) pcm.Add(data[i]);
                first = false; // 首音节不带字间静音，置位必须在插静音之后
            }
            AddSilence(pcm, sr, bps, TailMs);

            outPath = Path.Combine(Path.GetTempPath(), $"jyutping_concat_{epoch}_{System.Guid.NewGuid():N}.wav");
            using (var fw = new WaveFileWriter(outPath, new WaveFormat(sr, 16, 1)))
                fw.Write(pcm.ToArray(), 0, pcm.Count);
            lock (CreatedLock) Created.Add((outPath, epoch));
            PruneOld(epoch);
            return outPath;
        }
        catch
        {
            if (outPath != null)
                try { File.Delete(outPath); } catch { /* 清理失败无妨 */ }
            return null;
        }
    }

    /// <summary>清理比当前播放世代旧至少两代的临时 WAV；删不掉的留在列表里等退出重试。</summary>
    private static void PruneOld(long currentEpoch)
    {
        var cutoff = currentEpoch - KeepGenerations;
        lock (CreatedLock)
        {
            for (var i = Created.Count - 1; i >= 0; i--)
            {
                var (path, gen) = Created[i];
                if (gen > cutoff) continue;
                try
                {
                    File.Delete(path);
                    Created.RemoveAt(i);
                }
                catch { /* 仍被占用，留到退出 CleanupAll */ }
            }
        }
    }

    /// <summary>退出时统一删除所有拼接临时 WAV。</summary>
    internal static void CleanupAll()
    {
        lock (CreatedLock)
        {
            foreach (var (p, _) in Created)
                try { File.Delete(p); } catch { /* 文件可能仍被占用 */ }
            Created.Clear();
        }
    }

    // 自测观察口
    internal static int TrackedCountForTest
    {
        get { lock (CreatedLock) return Created.Count; }
    }

    private static int LastActive(byte[] pcm, int bps, int sr)
    {
        // 按 10ms 窗找最后一个有声窗，返回其后沿（样本索引）
        int win = sr / 100 * bps;
        int n = pcm.Length / win;
        for (int i = n - 1; i >= 0; i--)
        {
            int off = i * win;
            int len = System.Math.Min(win, pcm.Length - off);
            for (int j = 0; j + bps <= len; j += bps)
            {
                short s = System.BitConverter.ToInt16(pcm, off + j);
                if (System.Math.Abs(s) > 200)
                    return off + len;
            }
        }
        return 0;
    }

    private static void AddSilence(List<byte> pcm, int sr, int bps, int ms)
    {
        int count = sr * ms / 1000 * bps;
        for (int i = 0; i < count; i++) pcm.Add(0);
    }
}
