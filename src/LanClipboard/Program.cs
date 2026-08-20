using LanClipboard.App;

namespace LanClipboard;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        LaunchOptions options;
        try { options = LaunchOptions.Parse(args); }
        catch (ArgumentException ex)
        {
            MessageBox.Show(ex.Message + "\n\n示例：\nLanClipboard.exe --profile A --port 45832",
                "LAN Clipboard 启动参数", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var singleInstance = new Mutex(true, $@"Local\LAN-Clipboard-{options.InstanceKey}", out var created);
        if (!created)
        {
            MessageBox.Show($"LAN Clipboard 实例“{options.InstanceKey}”已在运行。", "LAN Clipboard",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.Run(new TrayApplicationContext(options));
    }
}
