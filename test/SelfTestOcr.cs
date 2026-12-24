using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace JyutPingPopup;

/// <summary>
/// OCR 自检：画含中文的图，离线识别，验证 Windows.Media.Ocr 引擎可用，
/// 以及按需 2x 放大 + 拉对比确实救回浅灰字与复杂小字。无中文包则 SKIPPED。
/// </summary>
public static class SelfTestOcr
{
    public static void Run()
    {
        var log = new List<string>();
        log.Add("supported\t" + Ocr.IsChineseSupported());
        if (!Ocr.IsChineseSupported())
        {
            log.Add("result\tSKIPPED (no zh-Hans/zh-Hant OCR engine on this machine)");
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "selftest_ocr.txt"), log);
            System.Windows.Application.Current.Shutdown();
            return;
        }

        using var bmp = new Bitmap(420, 130, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            using var font = new Font("Microsoft YaHei", 48, FontStyle.Bold);
            g.DrawString("你好粤語", font, Brushes.Black, 10, 25);
        }

        var text = Task.Run(() => Ocr.RecognizeAsync(bmp)).GetAwaiter().GetResult();
        log.Add("recognized\t" + text);
        log.Add("hasNi\t" + text.Contains("你"));
        log.Add("hasYue\t" + (text.Contains("粤") || text.Contains("粵")));

        // 浅灰字：原图易掉字，2x + 拉对比应救回至少 6 个汉字
        using var gray = MakeText("鬱鬱蒼蒼粵語拼音", 20, Brushes.LightGray);
        var grayText = Task.Run(() => Ocr.RecognizeAsync(gray)).GetAwaiter().GetResult();
        var grayCjk = Jyutping.KeepCjk(grayText);
        log.Add("gray_recognized\t" + grayText);
        log.Add("gray_cjk_count\t" + grayCjk.Length);
        log.Add("gray_enhanced_ok\t" + (grayCjk.Length >= 6));

        // 16px 复杂繁体小字：原图几乎为空，放大后应救回至少 8 个汉字
        using var small = MakeText("彈琴鬱鬱蒼蒼鸚鵡粵語拼音", 16, Brushes.Black);
        var smallText = Task.Run(() => Ocr.RecognizeAsync(small)).GetAwaiter().GetResult();
        var smallCjk = Jyutping.KeepCjk(smallText);
        log.Add("small_recognized\t" + smallText);
        log.Add("small_cjk_count\t" + smallCjk.Length);
        log.Add("small_enhanced_ok\t" + (smallCjk.Length >= 8));

        // 择优判据：词表覆盖优先于字数，「鸚鵡」命中词表胜过更长的拆字「弓單琴」
        var pick = Ocr.Best(new List<string> { "弓單琴", "鸚鵡" });
        log.Add("lexicon_pick\t" + pick);
        log.Add("lexicon_ok\t" + (pick == "鸚鵡"));
        var pick2 = Ocr.Best(new List<string> { "彈琴鬱鬱蒼蒼生鵡粤語拼音", "彈琴鬱鬱蒼蒼鸚鵡粵語拼音" });
        log.Add("lexicon_ok2\t" + (pick2 == "彈琴鬱鬱蒼蒼鸚鵡粵語拼音"));

        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "selftest_ocr.txt"), log);
        System.Windows.Application.Current.Shutdown();
    }

    private static Bitmap MakeText(string text, int fontPx, Brush brush)
    {
        using var probe = new Bitmap(1, 1);
        using var g0 = Graphics.FromImage(probe);
        using var font = new Font("Microsoft YaHei", fontPx, FontStyle.Regular, GraphicsUnit.Pixel);
        var sz = g0.MeasureString(text, font);
        var bmp = new Bitmap((int)sz.Width + 40, (int)sz.Height + 40, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.DrawString(text, font, brush, 20, 20);
        return bmp;
    }
}
