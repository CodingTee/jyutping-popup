using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace JyutPingPopup;

/// <summary>
/// OCR 自检：画含中文的图，离线识别，验证 Windows.Media.Ocr 引擎在本机可用，
/// 以及低对比度增强路径确实改善识别。若系统没有中文识别包，写 SKIPPED 并以 0 退出。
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

        // 低对比度浅灰字：原图易掉字，增强路径应救回至少 6 个汉字
        using var gray = MakeGray("鬱鬱蒼蒼粵語拼音", 20);
        var grayText = Task.Run(() => Ocr.RecognizeAsync(gray)).GetAwaiter().GetResult();
        var grayCjk = Jyutping.KeepCjk(grayText);
        log.Add("gray_recognized\t" + grayText);
        log.Add("gray_cjk_count\t" + grayCjk.Length);
        log.Add("gray_enhanced_ok\t" + (grayCjk.Length >= 6));

        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "selftest_ocr.txt"), log);
        System.Windows.Application.Current.Shutdown();
    }

    private static Bitmap MakeGray(string text, int fontPx)
    {
        using var probe = new Bitmap(1, 1);
        using var g0 = Graphics.FromImage(probe);
        using var font = new Font("Microsoft YaHei", fontPx, FontStyle.Regular, GraphicsUnit.Pixel);
        var sz = g0.MeasureString(text, font);
        var bmp = new Bitmap((int)sz.Width + 40, (int)sz.Height + 40, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.DrawString(text, font, Brushes.LightGray, 20, 20);
        return bmp;
    }
}
