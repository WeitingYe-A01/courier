namespace LanClipboard.App;

public sealed class StatusForm : Form
{
    private readonly Func<string> _statusProvider;
    private readonly ActivityLog _activity;
    private readonly RichTextBox _status = CreateBox();
    private readonly RichTextBox _sent = CreateBox();
    private readonly RichTextBox _received = CreateBox();
    private readonly PictureBox _receivedImage = new()
    {
        Dock = DockStyle.Fill,
        SizeMode = PictureBoxSizeMode.Zoom,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Color.FromArgb(245, 245, 245)
    };
    private readonly Label _receivedImageCaption = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true
    };
    private int _receivedImageVersion = -1;

    public StatusForm(Func<string> statusProvider, ActivityLog activity)
    {
        _statusProvider = statusProvider;
        _activity = activity;
        Text = "LAN Clipboard 状态与传输记录";
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        MinimumSize = new Size(680, 520);
        ClientSize = new Size(820, 650);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            ColumnCount = 2,
            RowCount = 2
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 210));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var statusGroup = Group("运行状态", _status);
        layout.Controls.Add(statusGroup, 0, 0);
        layout.SetColumnSpan(statusGroup, 2);
        layout.Controls.Add(Group("发送记录（最多 50 条，仅内存）", _sent), 0, 1);
        layout.Controls.Add(Group("接收记录与最近图片（仅内存）", CreateReceivedPanel()), 1, 1);
        Controls.Add(layout);

        _activity.Changed += ActivityChanged;
        RefreshContent();
    }

    public void RefreshContent()
    {
        _status.Text = _statusProvider();
        _sent.Text = EmptyText(_activity.SentText);
        _received.Text = EmptyText(_activity.ReceivedText);
        _sent.SelectionStart = _sent.TextLength;
        _sent.ScrollToCaret();
        _received.SelectionStart = _received.TextLength;
        _received.ScrollToCaret();
        RefreshReceivedImage();
    }

    private void ActivityChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke((Action)RefreshContent);
        else RefreshContent();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _activity.Changed -= ActivityChanged;
        var image = _receivedImage.Image;
        _receivedImage.Image = null;
        image?.Dispose();
        base.OnFormClosed(e);
    }

    private Control CreateReceivedPanel()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        panel.Controls.Add(_received, 0, 0);
        panel.Controls.Add(_receivedImageCaption, 0, 1);
        panel.Controls.Add(_receivedImage, 0, 2);
        return panel;
    }

    private void RefreshReceivedImage()
    {
        var snapshot = _activity.GetLatestReceivedImage();
        _receivedImageCaption.Text = snapshot.Caption;
        if (snapshot.Version == _receivedImageVersion) return;
        _receivedImageVersion = snapshot.Version;

        Image? replacement = null;
        if (snapshot.Bytes is not null)
        {
            using var stream = new MemoryStream(snapshot.Bytes);
            using var decoded = Image.FromStream(stream, true, true);
            replacement = new Bitmap(decoded);
        }
        var previous = _receivedImage.Image;
        _receivedImage.Image = replacement;
        previous?.Dispose();
    }

    private static GroupBox Group(string title, Control content)
    {
        var group = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        group.Controls.Add(content);
        return group;
    }

    private static RichTextBox CreateBox() => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        BackColor = SystemColors.Window,
        Font = new Font("Microsoft YaHei UI", 9F),
        DetectUrls = false
    };

    private static string EmptyText(string value) => string.IsNullOrEmpty(value) ? "暂无记录" : value;
}
