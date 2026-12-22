using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace JyutPingPopup;

/// <summary>发音功能自测：语音选声、开关存储、按钮显隐。不发实际声音，结果写 selftest_speak.txt。</summary>
public static class SelfTestSpeak
{
    private static readonly List<string> Log = new();

    public static void Run()
    {
        var dir = AppContext.BaseDirectory;

        // 弹窗落点：用纯计算验证不同 DPI 缩放与工作区夹取，单显示器机器也能测多屏算法
        var wa1 = new System.Drawing.Rectangle(0, 0, 1920, 1080);
        var p1 = PopupWindow.ComputePlacement(300, 300, 200, 100, wa1, 1.0);
        Check("placement_scale_1", $"{p1.Left},{p1.Top}", "316,320");
        var wa2 = new System.Drawing.Rectangle(1920, 0, 1280, 1024);
        var p2 = PopupWindow.ComputePlacement(2000, 300, 200, 100, wa2, 1.5);
        Check("placement_scale_1_5", $"{p2.Left},{p2.Top}", "2024,330");
        var p3 = PopupWindow.ComputePlacement(3190, 1000, 200, 100, wa2, 1.5);
        Check("placement_clamp", $"{p3.Left},{p3.Top}", "3000,924");

        // 热键冲突：另两个重复要拦，改成自己的旧值不算冲突
        var quit = new Hotkey { Ctrl = true, Shift = true, Key = 81, KeyName = "Q" };
        var pause = new Hotkey { Ctrl = true, Shift = true, Key = 80, KeyName = "P" };
        var ocr = new Hotkey { Ctrl = true, Shift = true, Key = 76, KeyName = "L" };
        Check("hotkey_conflict_pause",
            App.FindHotkeyConflict(pause, App.CaptureTarget.Quit, quit, pause, ocr) ?? "none", "暂停捕获");
        Check("hotkey_conflict_ocr",
            App.FindHotkeyConflict(ocr, App.CaptureTarget.Pause, quit, pause, ocr) ?? "none", "截图识字");
        Check("hotkey_conflict_self_ok",
            App.FindHotkeyConflict(quit, App.CaptureTarget.Quit, quit, pause, ocr) ?? "none", "none");

        // 真人音节库：随软件分发，按卡片注音查表
        Check("voice_bank_available", VoiceBank.IsAvailable ? "true" : "false", "true");
        Check("voice_has_aap3", VoiceBank.HasSyllable("aap3") ? "true" : "false", "true");
        Check("voice_has_gau6", VoiceBank.HasSyllable("gau6") ? "true" : "false", "true");
        Check("voice_has_seoi2", VoiceBank.HasSyllable("seoi2") ? "true" : "false", "true");
        // 缩读音节别名：标准音节复制改名，让口语语气词走真人音；回退测试改用不存在的音节
        var aliasAll = true;
        foreach (var s in new[] { "a1", "a3", "ga3", "ga4", "la1", "la3", "la4", "ma3", "za1", "za3" })
            if (!VoiceBank.HasSyllable(s)) aliasAll = false;
        Check("voice_alias_all_10", aliasAll ? "true" : "false", "true");
        Check("voice_miss_unknown", VoiceBank.HasSyllable("zzzz9") ? "true" : "false", "false");
        var aliasPlan = VoicePlayer.BuildPlan("你入來啦");
        Check("voice_plan_alias_last", aliasPlan != null && aliasPlan.Count > 0
            ? Path.GetFileName(aliasPlan[aliasPlan.Count - 1]) : "null", "la1.mp3");
        var duckPlan = VoicePlayer.BuildPlan("鸭子");
        Check("voice_plan_duck_count", duckPlan?.Count.ToString() ?? "null", "2");
        Check("voice_plan_duck_first", duckPlan != null && duckPlan.Count > 0
            ? Path.GetFileName(duckPlan[0]) : "null", "aap3.mp3");
        var waterPlan = VoicePlayer.BuildPlan("一嚿水");
        Check("voice_plan_water_count", waterPlan?.Count.ToString() ?? "null", "3");

        // 方案 C：多音节拼接生成单条临时 WAV，时长 = 各音节波形 + 2*间隔 + 尾静音
        if (waterPlan != null && waterPlan.Count == 3)
        {
            var merged = VoiceConcat.Concat(waterPlan, -1);
            Check("concat_created", merged != null && File.Exists(merged) ? "yes" : "no", "yes");
            if (merged != null)
            {
                using var wr = new NAudio.Wave.AudioFileReader(merged);
                double sec = wr.TotalTime.TotalSeconds;
                Check("concat_short_gap", sec > 0.6 && sec < 1.6 ? "yes" : "no", "yes");
                // 首音节不带字间静音：合并音频的前导静音不得超过源 MP3 解码后的
                // 前导静音 + 5ms（回归：first 置位曾提前，导致多出 40ms 前导静音）。
                // MP3 解码自带约 26ms encoder delay，且必须与 Concat 用同一解码路径
                // （Mp3FileReader，不剥 delay），所以只能和源比，不能卡绝对值。
                double LeadSilenceMs(string path)
                {
                    if (path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                    {
                        using var mp3 = new NAudio.Wave.Mp3FileReader(path);
                        using var pcm = NAudio.Wave.WaveFormatConversionStream.CreatePcmStream(mp3);
                        return FirstActiveOffsetMs(pcm);
                    }
                    using var wav = new NAudio.Wave.WaveFileReader(path);
                    return FirstActiveOffsetMs(wav);
                }
                var srcLead = LeadSilenceMs(waterPlan[0]);
                var mergedLead = LeadSilenceMs(merged);
                Check("concat_no_leading_silence", mergedLead <= srcLead + 5.0 ? "yes" : "no", "yes");
            }
        }

        // BMP 外汉字（代理对）：注音不丢字，真人库能出完整播放计划
        // readings 行不直接索引 astral[0..2]：count 不对时抛异常会让套件中途死、不写输出文件
        var astral = Jyutping.Annotate("\U00020ED8𠻘聲");
        Check("annotate_astral_count", astral.Count.ToString(), "3");
        var joined = astral.Count == 3
            ? $"{astral[0].Reading}:{astral[1].Reading}:{astral[2].Reading}" : "short";
        Check("annotate_astral_readings", joined, "coet6:coet2:seng1");
        Check("keepcjk_astral", Jyutping.KeepCjk("x\U00020ED8y").Length == 2 ? "yes" : "no", "yes");
        var astralPlan = VoicePlayer.BuildPlan("\U00020ED8𠻘聲");
        Check("voice_plan_astral", astralPlan != null && astralPlan.Count > 0 ? Path.GetFileName(astralPlan[0]) : "null", "coet6.mp3");

        // 「卅」双音节字：词读音 4 音节 3 字，saa1 aa6 归「卅」，末字不吃错位音节
        var sau = Jyutping.Annotate("年卅晚");
        var sauJoined = sau.Count == 3 ? $"{sau[0].Reading}:{sau[1].Reading}:{sau[2].Reading}" : "short";
        Check("annotate_double_syllable", sauJoined, "nin4:saa1 aa6:maan5");
        var sauPlan = VoicePlayer.BuildPlan("年卅晚");
        Check("voice_plan_double_syllable", sauPlan?.Count.ToString() ?? "null", "4");

        // maxWord=6：6 字词整词命中（此前 5 字上限永远试不到）
        var six = Jyutping.Annotate("不分青紅皂白");
        var sixFirst = six.Count > 0 ? six[0].Reading : "";
        Check("annotate_six_char_word", six.Count.ToString() + ":" + sixFirst, "6:bat1");

        // 词内标点：不占音节，读音不错位（逗号空读音，后面各字对准自己的音节）
        var comma = Jyutping.Annotate("笑左，笑埋右");
        var commaJoined = comma.Count == 6
            ? string.Join("|", comma.Select(c => c.Reading)) : "short";
        Check("annotate_punct_in_word", commaJoined, "siu3|zo2||siu3|maai4|jau6");
        var commaPlan = VoicePlayer.BuildPlan("笑左，笑埋右");
        Check("voice_plan_punct_count", commaPlan?.Count.ToString() ?? "null", "5");

        // 1. 真人库关：朗读必须失败（模拟音频数据缺失）
        VoiceBank.SetAvailableForTest(false);
        Check("speak_no_voice", SpeechService.Speak("你好") ? "true" : "false", "false");
        VoiceBank.SetAvailableForTest(null);

        // 2. 设置存储：写 -> 读 -> 还回原值，验证默认与往返
        var wasEnabled = SpeechSettings.GetEnabled();
        SpeechSettings.SetEnabled(true);
        Check("set_enabled_on", SpeechSettings.GetEnabled() ? "true" : "false", "true");
        SpeechSettings.SetEnabled(wasEnabled);

        // 3. 弹窗按钮显隐 + 命中标记（用 Dispatcher 跑，窗口需要 UI 线程）
        var done = false;
        var dispatcher = System.Windows.Application.Current.Dispatcher;
        dispatcher.BeginInvoke(new System.Action(() =>
        {
            var popup = new PopupWindow();
            popup.Show(); // 生产路径在 App 启动时已 Show；这里也要有 HWND 才能测 PointToScreen
            var items = Jyutping.Annotate("你好");

            // 无语音 + 开关开：按钮必须隐藏（真人库关掉）
            SpeechSettings.SetEnabled(true);
            VoiceBank.SetAvailableForTest(false);
            popup.Render(items, "");
            Check("btn_hidden_no_voice", popup.SpeakBtnVisibilityForTest.ToString(), "Collapsed");

            // 有真人库 + 开关开：按钮显示，且朗读文本是原文汉字
            VoiceBank.SetAvailableForTest(null);
            popup.Render(items, "");
            Check("btn_shown_with_voice", popup.SpeakBtnVisibilityForTest.ToString(), "Visible");
            Check("speak_text", popup.SpeakTextForTest, "你好");
            Check("card_not_hittable", popup.CardHitTestForTest ? "true" : "false", "false");
            Check("btn_hittable", popup.SpeakBtnHitTestForTest ? "true" : "false", "true");

            // 真实命中测试：走真实的 ShowAt（它会在 UI 线程缓存按钮物理矩形），
            // 按钮中心必须命中 SpeakBtn，卡片中心不能命中它。这是「卡片穿透、按钮可点」的核心证据。
            popup.ShowAt(300, 300);
            popup.UpdateLayout();
            popup.UpdateLayout();
            // 注：旧的 VisualTreeHelper.HitTest（相对窗口坐标）已由下面的 hook_* 系列取代，
            // 后者用真实物理坐标从钩子线程验证，更贴近实际鼠标点击，也覆盖「卡片穿透」。

            // 钩子线程安全探测：全局鼠标钩子在独立线程调用 IsOnSpeakButton，
            // 若内部碰 WPF 视觉树会抛跨线程异常并卡住钩子（表现为划词卡死）。
            string hookCall;
            try
            {
                Exception? captured = null;
                var t2 = new System.Threading.Thread(() =>
                {
                    try { popup.IsOnSpeakButton(0, 0); }
                    catch (System.Exception ex) { captured = ex; }
                });
                t2.Start();
                if (!t2.Join(3000)) captured = new System.TimeoutException("hook call did not return in 3s");
                hookCall = captured == null ? "ok" : "threw:" + captured.GetType().Name;
            }
            catch (System.Exception ex) { hookCall = "threw:" + ex.GetType().Name; }
            Check("hook_thread_safe", hookCall, "ok");

            // 命中准确性：缓存矩形后，按钮中心必须命中，远处不能命中（均从钩子线程调用）
            var btnPhys = popup.SpeakBtnScreenPointForTest();
            bool hitCenter = false, hitFar = true;
            var t3 = new System.Threading.Thread(() =>
            {
                hitCenter = popup.IsOnSpeakButton((int)btnPhys.X, (int)btnPhys.Y);
                hitFar = popup.IsOnSpeakButton(-999, -999);
            });
            t3.Start();
            t3.Join(3000);
            Check("hook_hit_button_center", hitCenter ? "true" : "false", "true");
            Check("hook_hit_far_miss", hitFar ? "true" : "false", "false");

            // 截图留证：用多音字样本（有 footer），肉眼确认按钮没压住文字
            var shotItems = Jyutping.Annotate("兩好");
            popup.Render(shotItems, "");
            popup.Show();
            popup.UpdateLayout();
            popup.UpdateLayout();
            var shot = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)System.Math.Ceiling(popup.ActualWidth), (int)System.Math.Ceiling(popup.ActualHeight),
                96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            shot.Render(popup);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(shot));
            using (var fs = File.Create(Path.Combine(dir, "selftest_speak.png"))) enc.Save(fs);
            popup.Hide();

            // 开关关：即使有语音也不显示
            SpeechSettings.SetEnabled(false);
            popup.Render(items, "");
            Check("btn_hidden_when_off", popup.SpeakBtnVisibilityForTest.ToString(), "Collapsed");

            // 4. 设置界面：真人库缺失时开关置灰 + 提示，有真人库时恢复
            SpeechSettings.SetEnabled(true);
            VoiceBank.SetAvailableForTest(false);
            var mwNoVoice = new MainWindow();
            Check("speak_box_disabled_no_voice", mwNoVoice.SpeakBoxEnabledForTest ? "true" : "false", "false");
            Check("no_voice_hint_visible", mwNoVoice.NoVoiceHintForTest.ToString(), "Visible");

            // 截图留证：无语音时设置界面的置灰开关 + 安装提示条
            mwNoVoice.Show();
            mwNoVoice.UpdateLayout();
            var mwShot = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)System.Math.Ceiling(mwNoVoice.ActualWidth), (int)System.Math.Ceiling(mwNoVoice.ActualHeight),
                96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            mwShot.Render(mwNoVoice);
            var mwEnc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            mwEnc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(mwShot));
            using (var mwFs = File.Create(Path.Combine(dir, "selftest_speak_settings.png"))) mwEnc.Save(mwFs);
            mwNoVoice.Hide();

            VoiceBank.SetAvailableForTest(null);
            var mwVoice = new MainWindow();
            Check("speak_box_enabled_with_voice", mwVoice.SpeakBoxEnabledForTest ? "true" : "false", "true");
            Check("no_voice_hint_collapsed", mwVoice.NoVoiceHintForTest.ToString(), "Collapsed");

            SpeechSettings.SetEnabled(wasEnabled);
            VoicePlayer.ResetForTest();

            File.WriteAllLines(Path.Combine(dir, "selftest_speak.txt"), Log);
            done = true;
        }));

        var frame = new DispatcherFrame();
        var timer = new System.Threading.Timer(_ =>
        {
            if (done || !frame.Continue) frame.Continue = false;
        }, null, 1200, 100);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        timer.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    private static double FirstActiveOffsetMs(NAudio.Wave.WaveStream s)
    {
        var fmt = s.WaveFormat;
        var bps = fmt.BitsPerSample / 8 * fmt.Channels;
        var buf = new byte[fmt.SampleRate / 10 * bps]; // 100ms
        var n = s.Read(buf, 0, buf.Length);
        for (var i = 0; i + 2 <= n; i += bps)
        {
            short v = System.BitConverter.ToInt16(buf, i);
            if (System.Math.Abs(v) > 200) return i * 1000.0 / (fmt.SampleRate * bps);
        }
        return 1000.0;
    }

    private static void Check(string name, string actual, string expected)
    {
        Log.Add($"{name}\texpected={expected}\tactual={actual}\t{(actual == expected ? "PASS" : "FAIL")}");
    }

    private static string? FindNamedAncestor(System.Windows.DependencyObject? obj)
    {
        while (obj != null)
        {
            if (obj is System.Windows.FrameworkElement fe && !string.IsNullOrEmpty(fe.Name)) return fe.Name;
            obj = System.Windows.Media.VisualTreeHelper.GetParent(obj);
        }
        return null;
    }
}
