using System.Collections.Generic;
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
    // 简体、繁体各取一个引擎，两路结果互为候选；只装单包的机器自动降级为单引擎。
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

    // 引擎创建有开销，复用同一组实例；语言包在运行期不会变
    private static readonly Lazy<List<OcrEngine>> _engines =
        new(CreateEngines, LazyThreadSafetyMode.ExecutionAndPublication);

    private static List<OcrEngine> CreateEngines()
    {
        var list = new List<OcrEngine>();
        foreach (var tag in LangTags)
        {
            try
            {
                var e = OcrEngine.TryCreateFromLanguage(new Language(tag));
                if (e != null) list.Add(e);
            }
            catch { }
        }
        if (list.Count == 0)
        {
            try
            {
                var e = OcrEngine.TryCreateFromUserProfileLanguages();
                if (e != null) list.Add(e);
            }
            catch { }
        }
        return list;
    }

    /// <summary>把截图识别成文本。引擎不可用或非中文语境时返回空串。</summary>
    public static async Task<string> RecognizeAsync(Bitmap bitmap)
    {
        var engines = _engines.Value;
        if (engines.Count == 0) return "";

        var (lo, hi, span) = ContrastRange(bitmap);
        var cands = new List<string>();

        foreach (var engine in engines)
            cands.Add(await RecognizeOnceAsync(engine, bitmap));

        // 放大 + 拉对比 / Otsu 二值化救回小字、浅灰、细体、复杂繁体字。
        // 仅原图认出 <4 字或低对比度时补跑多候选，交给词表判据择优；清晰大字只跑原图。
        if (span < 140 || MaxCjk(cands) < 4)
        {
            using (var big = Enhance(bitmap, 2.0, lo, hi, span))
                if (big != null)
                    foreach (var engine in engines)
                        cands.Add(await RecognizeOnceAsync(engine, big));
            using (var big3 = Enhance(bitmap, 3.0, lo, hi, span))
                if (big3 != null)
                    foreach (var engine in engines)
                        cands.Add(await RecognizeOnceAsync(engine, big3));
            using var otsu = EnhanceOtsu(bitmap);
            if (otsu != null)
                foreach (var engine in engines)
                    cands.Add(await RecognizeOnceAsync(engine, otsu));
        }

        // 极端小字兜底：前面全部认不出汉字时补 1x 锐化，只增不减。
        if (MaxCjk(cands) == 0)
        {
            using var sharp = Sharpen(bitmap);
            if (sharp != null)
                foreach (var engine in engines)
                    cands.Add(await RecognizeOnceAsync(engine, sharp));
        }

        return Best(cands);
    }

    private static int MaxCjk(List<string> cands)
    {
        var max = 0;
        foreach (var c in cands)
        {
            var n = Jyutping.KeepCjk(c).Length;
            if (n > max) max = n;
        }
        return max;
    }

    // 按词表覆盖字数、字表命中字数、汉字数择优。
    // 拆错的「弓單」字数虽多，但撞不进粤拼词表，不会骗过正确的「彈」。
    internal static string Best(List<string> cands)
    {
        var chars = Jyutping.Chars;
        var words = Jyutping.Words;
        var best = "";
        (int Cov, int Hit, int Len) bestScore = (0, 0, 0);
        foreach (var c in cands)
        {
            var cjk = Jyutping.KeepCjk(c);
            if (cjk.Length == 0) continue;
            var hit = 0;
            foreach (var ch in cjk) if (chars.ContainsKey(ch.ToString())) hit++;
            var cov = 0;
            var i = 0;
            while (i < cjk.Length)
            {
                var take = 0;
                for (var len = System.Math.Min(6, cjk.Length - i); len > 0; len--)
                    if (words.ContainsKey(cjk.Substring(i, len))) { take = len; break; }
                if (take > 0) { cov += take; i += take; }
                else i++;
            }
            var score = (cov, hit, cjk.Length);
            if (score.CompareTo(bestScore) > 0) { bestScore = score; best = c; }
        }
        return best;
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

    /// <summary>2x 放大后按 Otsu 阈值二值化；太大或异常则返回 null。</summary>
    private static Bitmap? EnhanceOtsu(Bitmap src)
    {
        try
        {
            var w = src.Width * 2;
            var h = src.Height * 2;
            if (w <= 0 || h <= 0 || w > 6000 || h > 6000) return null;
            var big = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(big))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.DrawImage(src, 0, 0, w, h);
            }
            var (lo, hi, _) = ContrastRange(big);
            var data = big.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var bytes = new byte[data.Stride * h];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                var hist = new int[256];
                var total = 0;
                for (var i = 0; i < bytes.Length; i += 4)
                {
                    hist[(bytes[i] + bytes[i + 1] + bytes[i + 2]) / 3]++;
                    total++;
                }
                var sum = 0.0;
                for (var v = 0; v < 256; v++) sum += v * hist[v];
                double wB = 0, sumB = 0, maxVar = -1;
                var t = lo;
                for (var v = lo; v <= hi; v++)
                {
                    wB += hist[v];
                    if (wB == 0) continue;
                    var wF = total - wB;
                    if (wF == 0) break;
                    sumB += v * hist[v];
                    var d = sumB / wB - (sum - sumB) / wF;
                    var between = wB * wF * d * d;
                    if (between > maxVar) { maxVar = between; t = v; }
                }
                for (var i = 0; i < bytes.Length; i += 4)
                {
                    var v = (bytes[i] + bytes[i + 1] + bytes[i + 2]) / 3;
                    var nv = (byte)(v < t ? 0 : 255);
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

    /// <summary>1x 反锐化掩模，救回全灭的极小字；异常则返回 null。</summary>
    private static Bitmap? Sharpen(Bitmap src)
    {
        try
        {
            var big = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(big)) g.DrawImageUnscaled(src, 0, 0);
            var data = big.LockBits(new Rectangle(0, 0, big.Width, big.Height),
                ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var stride = data.Stride;
                var bytes = new byte[stride * big.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                var gray = new int[big.Width * big.Height];
                for (var y = 0; y < big.Height; y++)
                    for (var x = 0; x < big.Width; x++)
                    {
                        var i = y * stride + x * 4;
                        gray[y * big.Width + x] = (bytes[i] + bytes[i + 1] + bytes[i + 2]) / 3;
                    }
                for (var y = 1; y < big.Height - 1; y++)
                    for (var x = 1; x < big.Width - 1; x++)
                    {
                        var blur = 0;
                        for (var dy = -1; dy <= 1; dy++)
                            for (var dx = -1; dx <= 1; dx++)
                                blur += gray[(y + dy) * big.Width + (x + dx)];
                        blur /= 9;
                        var v = gray[y * big.Width + x];
                        var nv = (byte)System.Math.Max(0, System.Math.Min(255, v + (v - blur)));
                        var i = y * stride + x * 4;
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
