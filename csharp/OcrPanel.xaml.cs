using System.Windows;
using System.Windows.Controls;

namespace JyutPingPopup;

/// <summary>截图识字结果面板：上半部显示原始识别文本，下半部把中文逐字注上粤拼。</summary>
public partial class OcrPanel : Window
{
    public OcrPanel()
    {
        InitializeComponent();
    }

    public void ShowResults(string rawText)
    {
        var chinese = Jyutping.KeepCjk(rawText);
        // 先整段注音再截断（与划词路径一致，避免把「重量」这类词劈开），
        // 并复用 MaxChars 上限：密文本截图会识别出上千字，逐字渲染会把面板撑爆
        var items = Jyutping.Annotate(chinese);
        var note = "";
        if (items.Count > App.MaxChars)
        {
            note = $"仅显示前 {App.MaxChars} 字（共 {items.Count} 字）";
            items = items.GetRange(0, App.MaxChars);
        }
        RawText.Text = "识别原文：" + (rawText.Length == 0 ? "（空）" : rawText)
            + (note.Length > 0 ? "   " + note : "");

        if (items.Count == 0)
        {
            Footer.Text = "";
            Cells.Children.Add(new TextBlock
            {
                Text = "未识别到中文。",
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x99, 0x99, 0x99)),
                FontSize = 13,
                Margin = new Thickness(2)
            });
            return;
        }

        var polyphonic = new List<string>();
        foreach (var item in items)
        {
            var trad = S2Hk.Convert(item.Char);
            if (item.All.Count > 1) polyphonic.Add(trad + " " + string.Join("/", item.All));
            Cells.Children.Add(JyutCell.Build(item, trad, new Thickness(5, 2, 5, 6)));
        }

        Footer.Text = polyphonic.Count > 0 ? "多音：" + string.Join("   ", polyphonic) : "";
    }
}
