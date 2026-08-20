namespace LanClipboard.App;

public sealed class PairDeviceForm : Form
{
    private readonly TextBox _host;
    private readonly NumericUpDown _port;
    private readonly TextBox _code = new() { MaxLength = 6 };

    public string Host => _host.Text.Trim();
    public int Port => (int)_port.Value;
    public string PairingCode => _code.Text.Trim();

    public PairDeviceForm(string initialHost = "192.168.1.", int initialPort = 45832)
    {
        _host = new TextBox { Text = initialHost };
        _port = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = initialPort };
        Text = "配对设备";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = true;
        ClientSize = new Size(360, 165);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 2,
            RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 85));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(layout, 0, "IP 或主机名", _host);
        AddRow(layout, 1, "端口", _port);
        AddRow(layout, 2, "六位配对码", _code);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var ok = new Button { Text = "配对", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 1, 3);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK &&
            (string.IsNullOrWhiteSpace(Host) || PairingCode.Length != 6 ||
             !PairingCode.All(char.IsDigit)))
        {
            MessageBox.Show(this, "请输入有效的地址和六位数字配对码。", "LAN Clipboard",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    private static void AddRow(TableLayoutPanel panel, int row, string label, Control control)
    {
        panel.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        control.Dock = DockStyle.Fill;
        panel.Controls.Add(control, 1, row);
    }
}
