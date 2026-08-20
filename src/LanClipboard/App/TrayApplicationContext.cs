using System.Security.Cryptography.X509Certificates;
using System.Drawing.Imaging;
using LanClipboard.Infrastructure;
using LanClipboard.Models;
using LanClipboard.Network;
using LanClipboard.Security;

namespace LanClipboard.App;

public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly LaunchOptions _options;
    private readonly SettingsStore _store;
    private readonly PairingCodeService _pairing = new();
    private readonly NotifyIcon _tray;
    private readonly DesktopBridge _desktop;
    private readonly GlobalHotkeys _hotkeys = new();
    private readonly X509Certificate2 _certificate;
    private readonly LanServer _server;
    private readonly LanClient _client;
    private readonly ActivityLog _activity = new();
    private readonly (Keys Key, string Label)[] _shortcuts;
    private bool _exiting;
    private bool _serverReady;
    private StatusForm? _statusForm;

    public TrayApplicationContext(LaunchOptions options)
    {
        _options = options;
        _store = new SettingsStore(options);
        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = $"LAN Clipboard{_options.DisplaySuffix}（正在启动）",
            Visible = true
        };
        _desktop = new DesktopBridge(_tray, () => _store.Current.ShowNotifications);
        _certificate = SecurityServices.GetOrCreateCertificate(_store.Current.DeviceId);
        _server = new LanServer(_store, _pairing, _desktop, _certificate, _activity);
        _client = new LanClient(_store, _certificate);
        _shortcuts = CreateShortcuts(options.Profile);
        _tray.ContextMenuStrip = BuildMenu();
        _tray.DoubleClick += (_, _) => ShowStatus();

        _hotkeys.Pressed += HandleHotkey;
        var failures = new List<string>();
        for (var index = 0; index < _shortcuts.Length; index++)
            if (!_hotkeys.Register(index + 1, _shortcuts[index].Key,
                    HotkeyModifiers.Control | HotkeyModifiers.Alt))
                failures.Add(_shortcuts[index].Label);
        if (failures.Count > 0)
            _desktop.Notify("快捷键注册失败", string.Join("、", failures) + " 已被其他程序占用。");

        _ = StartServerAsync();
    }

    private async Task StartServerAsync()
    {
        try
        {
            await _server.StartAsync();
            _serverReady = true;
            _tray.Text = $"LAN Clipboard{_options.DisplaySuffix}";
            _tray.ContextMenuStrip?.Dispose();
            _tray.ContextMenuStrip = BuildMenu();
            _desktop.Notify($"LAN Clipboard{_options.DisplaySuffix}", $"后台服务已启动，端口 {_store.Current.Port}。");
        }
        catch (Exception ex)
        {
            _tray.Text = $"LAN Clipboard{_options.DisplaySuffix}（服务启动失败）";
            _desktop.Notify("服务启动失败", ex.Message);
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        if (_options.IsSimulation)
        {
            menu.Items.Add($"模拟实例：{_options.Profile!.ToUpperInvariant()} · 端口 {_store.Current.Port}").Enabled = false;
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add("状态", null, (_, _) => ShowStatus());
        var codeItem = menu.Items.Add("生成配对码", null, (_, _) => ShowPairingCode());
        codeItem.Enabled = _serverReady;
        var pairItem = menu.Items.Add("配对新设备…", null, async (_, _) => await PairDeviceAsync());
        pairItem.Enabled = _serverReady;
        menu.Items.Add($"选择默认目标（{_shortcuts[2].Label}）", null, (_, _) => ShowTargetMenu());
        menu.Items.Add($"发送当前剪贴板（{_shortcuts[1].Label}）", null, async (_, _) => await SendAsync(false));
        menu.Items.Add("选择图片发送…", null, async (_, _) => await SendImageFileAsync());
        menu.Items.Add(new ToolStripSeparator());
        var notificationItem = new ToolStripMenuItem("显示所有系统通知")
        {
            Checked = _store.Current.ShowNotifications,
            CheckOnClick = true
        };
        notificationItem.Click += (_, _) =>
            _store.Update(s => s.ShowNotifications = notificationItem.Checked);
        menu.Items.Add(notificationItem);
        menu.Items.Add(_store.Current.ReceivePaused ? "恢复接收" : "暂停接收", null, (_, _) => ToggleReceive());
        menu.Items.Add("撤销全部配对", null, (_, _) => RevokeAll());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitThread());
        return menu;
    }

    private void ShowStatus()
    {
        try
        {
            if (_statusForm is { IsDisposed: false })
            {
                _statusForm.RefreshContent();
                PresentStatusForm(_statusForm);
                return;
            }
            _statusForm = new StatusForm(BuildStatusText, _activity);
            _statusForm.FormClosed += (_, _) => _statusForm = null;
            _statusForm.Show();
            PresentStatusForm(_statusForm);
        }
        catch (Exception ex)
        {
            _statusForm?.Dispose();
            _statusForm = null;
            MessageBox.Show($"无法打开状态窗口：{ex.Message}\n\n{ex.GetType().Name}",
                "LAN Clipboard", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void PresentStatusForm(Form form)
    {
        if (!form.Visible) form.Show();
        form.WindowState = FormWindowState.Normal;
        form.ShowInTaskbar = true;
        form.TopMost = true;
        form.BringToFront();
        form.Activate();
        form.BeginInvoke((Action)(() => form.TopMost = false));
    }

    private string BuildStatusText()
    {
        var ips = SecurityServices.LocalIpv4Addresses();
        var address = ips.Count == 0 ? "无可用 IPv4 地址" : string.Join(Environment.NewLine, ips);
        var target = _store.Current.Devices.FirstOrDefault(d => d.DeviceId == _store.Current.DefaultTargetDeviceId);
        var profile = _options.IsSimulation ? $"模拟实例：{_options.Profile!.ToUpperInvariant()}\n" : "";
        return profile + $"设备：{_store.Current.DeviceName}\n设备 ID：{_store.Current.DeviceId}\n" +
               $"监听端口：{_store.Current.Port}\nIPv4：{address}\n" +
               $"默认目标：{target?.DeviceName ?? "未设置"}\n" +
               $"接收状态：{(_store.Current.ReceivePaused ? "已暂停" : "正常")}\n" +
               $"所有系统通知：{(_store.Current.ShowNotifications ? "开启" : "关闭")}\n" +
               $"快捷键：选中文本 {_shortcuts[0].Label}；剪贴板 {_shortcuts[1].Label}；目标 {_shortcuts[2].Label}\n" +
               $"配置：{_store.ConfigPath}";
    }

    private void ShowPairingCode()
    {
        var value = _pairing.Create();
        MessageBox.Show($"配对码：{value.Code}\n\n5 分钟内有效，成功使用后立即失效。",
            "LAN Clipboard 配对码", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task PairDeviceAsync()
    {
        using var form = new PairDeviceForm(_options.IsSimulation ? "127.0.0.1" : "192.168.1.",
            _options.IsSimulation ? OtherSimulationPort() : 45832);
        if (form.ShowDialog() != DialogResult.OK) return;
        try
        {
            Cursor.Current = Cursors.WaitCursor;
            var device = await _client.PairAsync(form.Host, form.Port, form.PairingCode);
            _desktop.Notify("配对成功", $"已与 {device.DeviceName} 配对。");
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法完成配对：" + ex.Message, "LAN Clipboard",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { Cursor.Current = Cursors.Default; }
    }

    private void ShowTargetMenu()
    {
        var menu = new ContextMenuStrip();
        foreach (var device in _store.Current.Devices.Where(d => d.OutboundTokenProtected is not null))
        {
            var item = new ToolStripMenuItem(device.DeviceName)
            {
                Checked = device.DeviceId == _store.Current.DefaultTargetDeviceId,
                Tag = device.DeviceId
            };
            item.Click += (_, _) =>
            {
                var id = (Guid)item.Tag!;
                _store.Update(s => s.DefaultTargetDeviceId = id);
                _desktop.Notify("默认目标已更改", device.DeviceName);
                menu.Dispose();
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add("尚未配对设备").Enabled = false;
        menu.Closed += (_, _) => menu.Dispose();
        menu.Show(Cursor.Position);
    }

    private void ToggleReceive()
    {
        _store.Update(s => s.ReceivePaused = !s.ReceivePaused);
        _tray.ContextMenuStrip?.Dispose();
        _tray.ContextMenuStrip = BuildMenu();
        _tray.Text = _store.Current.ReceivePaused
            ? $"LAN Clipboard{_options.DisplaySuffix}（接收已暂停）"
            : $"LAN Clipboard{_options.DisplaySuffix}";
    }

    private void RevokeAll()
    {
        if (MessageBox.Show("确定撤销全部已配对设备吗？", "LAN Clipboard",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _store.Update(s =>
        {
            s.Devices.Clear();
            s.DefaultTargetDeviceId = null;
        });
    }

    private async void HandleHotkey(int id)
    {
        if (id == 3) { ShowTargetMenu(); return; }
        await SendAsync(id == 1);
    }

    private async Task SendAsync(bool captureSelection)
    {
        var target = _store.Current.Devices.FirstOrDefault(d => d.DeviceId == _store.Current.DefaultTargetDeviceId);
        if (target is null)
        {
            _desktop.Notify("无法发送", "请先配对并选择默认目标设备。");
            return;
        }

        ClipboardPayload? previous = null;
        ClipboardPayload? payload = null;
        try
        {
            if (captureSelection)
            {
                previous = _desktop.ReadClipboard();
                payload = _desktop.CaptureSelectedText();
            }
            else payload = _desktop.ReadClipboard();
            if (payload is null) throw new InvalidOperationException("没有可发送的文本或图片。");
            if (payload.ImageBytes?.Length > 20 * 1024 * 1024)
                throw new InvalidOperationException("图片超过 20 MB 限制。");
            if (payload.Text is not null && System.Text.Encoding.UTF8.GetByteCount(payload.Text) > 1024 * 1024)
                throw new InvalidOperationException("文本超过 1 MB 限制。");

            await _client.SendAsync(target, payload);
            _activity.RecordSent(target.DeviceName, payload, true);
            _desktop.Notify("发送成功", $"内容已发送到 {target.DeviceName}。");
        }
        catch (Exception ex)
        {
            if (payload is not null) _activity.RecordSent(target.DeviceName, payload, false, ex.Message);
            _desktop.Notify("发送失败", ex.Message);
        }
        finally
        {
            if (previous is not null)
            {
                try { Restore(previous); }
                catch { _desktop.Notify("剪贴板恢复失败", "原剪贴板内容未能恢复。"); }
            }
        }
    }

    private async Task SendImageFileAsync()
    {
        var target = _store.Current.Devices.FirstOrDefault(d => d.DeviceId == _store.Current.DefaultTargetDeviceId);
        if (target is null)
        {
            _desktop.Notify("无法发送", "请先配对并选择默认目标设备。");
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "选择要发送的图片",
            Filter = "支持的图片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg;*.jpeg)|*.jpg;*.jpeg",
            CheckFileExists = true,
            Multiselect = false,
            DereferenceLinks = true
        };
        if (dialog.ShowDialog() != DialogResult.OK) return;

        ClipboardPayload? payload = null;
        try
        {
            using var input = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var image = Image.FromStream(input, true, true);
            if ((long)image.Width * image.Height > 100_000_000)
                throw new InvalidOperationException("图片像素总数超过 1 亿限制。");
            using var output = new MemoryStream();
            image.Save(output, ImageFormat.Png);
            if (output.Length > 20L * 1024 * 1024)
                throw new InvalidOperationException("图片转为 PNG 后超过 20 MB 限制。");
            payload = new ClipboardPayload("image", null, output.ToArray());
            await _client.SendAsync(target, payload);
            _activity.RecordSent(target.DeviceName, payload, true);
            _desktop.Notify("发送成功", $"图片已发送到 {target.DeviceName}。");
        }
        catch (Exception ex)
        {
            if (payload is not null) _activity.RecordSent(target.DeviceName, payload, false, ex.Message);
            else _activity.RecordSent(target.DeviceName,
                new ClipboardPayload("image", null, []), false, ex.Message);
            _desktop.Notify("图片发送失败", ex.Message);
        }
    }

    private int OtherSimulationPort() => _store.Current.Port == 45832 ? 45833 : 45832;

    private static (Keys Key, string Label)[] CreateShortcuts(string? profile)
    {
        var first = string.Equals(profile, "b", StringComparison.OrdinalIgnoreCase) ? 9 : 6;
        return
        [
            ((Keys)((int)Keys.F1 + first - 1), $"Ctrl+Alt+F{first}"),
            ((Keys)((int)Keys.F1 + first), $"Ctrl+Alt+F{first + 1}"),
            ((Keys)((int)Keys.F1 + first + 1), $"Ctrl+Alt+F{first + 2}")
        ];
    }

    private void Restore(ClipboardPayload payload)
    {
        if (payload.Type == "text" && payload.Text is not null) _desktop.SetText(payload.Text);
        else if (payload.ImageBytes is not null) _desktop.SetPng(payload.ImageBytes);
    }

    protected override async void ExitThreadCore()
    {
        if (_exiting) return;
        _exiting = true;
        _hotkeys.Dispose();
        _tray.Visible = false;
        _statusForm?.Close();
        await _server.DisposeAsync();
        _tray.Dispose();
        _desktop.Dispose();
        base.ExitThreadCore();
    }
}
