using System.IO;
using WinApp = System.Windows.Application;

namespace JyutPingPopup;

/// <summary>
/// 自测宿主：转发与旧版主 exe 相同的 --selftest* 参数。
/// 各测试内部依赖 Application.Current（Dispatcher / Shutdown），宿主负责建 Application。
/// 除 --selftest 外，其余测试完成时自行 Shutdown，宿主只在异常时强制收尾。
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var name = args.FirstOrDefault() ?? "";
        var map = new Dictionary<string, Action>
        {
            ["--selftest"] = () => SelfTest.Run(Path.Combine(AppContext.BaseDirectory, "selftest_cs.txt")),
            ["--selftest-ui"] = SelfTestUi.Run,
            ["--selftest-clip"] = SelfTestClip.Run,
            ["--selftest-cliprace"] = SelfTestClipRace.Run,
            ["--selftest-footer"] = SelfTestFooter.Run,
            ["--selftest-ocr"] = SelfTestOcr.Run,
            ["--selftest-region"] = SelfTestRegion.Run,
            ["--selftest-ocrpanel"] = SelfTestOcrPanel.Run,
            ["--selftest-clipimage"] = SelfTestClipImage.Run,
            ["--selftest-speak"] = SelfTestSpeak.Run,
            ["--selftest-perf"] = SelfTestPerf.Run,
            ["--selftest-concatplay"] = SelfTestConcatPlay.Run,
        };

        if (!map.TryGetValue(name, out var run))
        {
            Console.WriteLine("usage: JyutPingPopup.Tests.exe " + string.Join(" | ", map.Keys));
            return 2;
        }

        var app = new WinApp { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        var code = 0;
        app.Startup += (_, _) =>
        {
            try
            {
                run();
                if (name == "--selftest") app.Shutdown(); // 该项不自行收尾
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                app.Shutdown();
                code = 1;
            }
        };
        app.Run();
        return code;
    }
}
