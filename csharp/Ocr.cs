using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace JyutPingPopup;

/// <summary>
/// Windows 自带离线 OCR（Windows.Media.Ocr）。不联网、不泄密，中文随系统语言包提供。
/// 把一张截图 Bitmap 识别成文本；识别不到中文时返回空串，由上层决定要不要弹面板。
/// </summary>
public static class Ocr
{
    // 简体优先，繁体兜底；本机两个标签走同一识别模型，但只装了繁体包的机器需要后者才不误报。
    private static readonly string[] LangTags = { "zh-Hans", "zh-Hant" };

    public static bool IsChineseSupported()
    {
        foreach (var tag in LangTags)
        {
            try { if (OcrEngine.IsLanguageSupported(new Language(tag))) return true; }
            catch { }
        }
        return false;
    }

    private static OcrEngine? CreateEngine()
    {
        foreach (var tag in LangTags)
        {
            try
            {
                var e = OcrEngine.TryCreateFromLanguage(new Language(tag));
                if (e != null) return e;
            }
            catch { }
        }
        try { return OcrEngine.TryCreateFromUserProfileLanguages(); }
        catch { return null; }
    }

    /// <summary>把截图识别成文本。引擎不可用或非中文语境时返回空串。</summary>
    public static async Task<string> RecognizeAsync(Bitmap bitmap)
    {
        var engine = CreateEngine();
        if (engine == null) return "";

        var best = await RecognizeOnceAsync(engine, bitmap);
        var bestCjk = Jyutping.KeepCjk(best).Length;

        // Windows OCR 对浅灰字、小字、复杂繁体字会掉字。只在确有必要时补跑一次增强，
        // 清晰正常字只跑原图一次：实测放大反而会把「彈」拆成「弓單」，绝不能无脑全开。
        var (lo, hi, span) = ContrastRange(bitmap);
        if (span < 140) // 低对比度（浅灰字）：只拉对比，不放大
        {
            using var stretched = Enhance(bitmap, 1.0, lo, hi, span);
            if (stretched != null)
                Better(await RecognizeOnceAsync(engine, stretched), ref best, ref bestCjk);
        }
        if (bestCjk <= 2) // 几乎没认出（小字 / 孤立复杂字）：放大 2x + 拉对比兜底
        {
            using var big = Enhance(bitmap, 2.0, lo, hi, span);
            if (big != null)
                Better(await RecognizeOnceAsync(engine, big), ref best, ref bestCjk);
        }
        return best;
    }

    private static void Better(string candidate, ref string best, ref int bestCjk)
    {
        var n = Jyutping.KeepCjk(candidate).Length;
        if (n > bestCjk) { best = candidate; bestCjk = n; }
    }

    private static async Task<string> RecognizeOnceAsync(OcrEngine engine, Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        // PNG -> IRandomAccessStream -> SoftwareBitmap -> OCR 要求的 Bgra8/Premultiply
        using var ras = ms.AsRandomAccessStream();
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(ras);
        using SoftwareBitmap src = await decoder.GetSoftwareBitmapAsync();
        using SoftwareBitmap converted =
            SoftwareBitmap.Convert(src, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

        OcrResult? result = await engine.RecognizeAsync(converted);
        return result?.Text ?? "";
    }

    /// <summary>采样灰度 2%~98% 分位，判断对比度跨度；异常时返回 255（跳过增强）。</summary>
    private static (int Lo, int Hi, int Span) ContrastRange(Bitmap bmp)
    {
        try
        {
            var r = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var stride = data.Stride;
                var bytes = new byte[stride * bmp.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                var hist = new int[256];
                var step = 4 * 4; // 每 4 个像素采 1 个，4K 截图也不慢
                var count = 0;
                for (var i = 0; i < bytes.Length; i += step)
                {
                    hist[(bytes[i] + bytes[i + 1] + bytes[i + 2]) / 3]++;
                    count++;
                }
                int lo = 0, hi = 255, acc = 0;
                for (var v = 0; v < 256; v++) { acc += hist[v]; if (acc >= count * 0.02) { lo = v; break; } }
                acc = 0;
                for (var v = 255; v >= 0; v--) { acc += hist[v]; if (acc >= count * 0.02) { hi = v; break; } }
                return (lo, hi, System.Math.Max(1, hi - lo));
            }
            finally { bmp.UnlockBits(data); }
        }
        catch { return (0, 255, 255); }
    }

    /// <summary>按 scale 放大并把灰度对比度拉到 0..255；太大或异常则返回 null 跳过。</summary>
    private static Bitmap? Enhance(Bitmap src, double scale, int lo, int hi, int span)
    {
        try
        {
            var w = (int)System.Math.Round(src.Width * scale);
            var h = (int)System.Math.Round(src.Height * scale);
            if (w <= 0 || h <= 0 || w > 6000 || h > 6000) return null;
            var big = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(big))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.DrawImage(src, 0, 0, w, h);
            }
            var data = big.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var bytes = new byte[data.Stride * h];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                for (var i = 0; i < bytes.Length; i += 4)
                {
                    var v = (bytes[i] + bytes[i + 1] + bytes[i + 2]) / 3;
                    var nv = (byte)System.Math.Max(0, System.Math.Min(255, (v - lo) * 255 / span));
                    bytes[i] = bytes[i + 1] = bytes[i + 2] = nv;
                    bytes[i + 3] = 255;
                }
                System.Runtime.InteropServices.Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
            }
            finally { big.UnlockBits(data); }
            return big;
        }
        catch { return null; }
    }
}
