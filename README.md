# LAN Clipboard

LAN Clipboard 是一个不依赖浏览器的 Windows 原生后台托盘程序。它在同一局域网的 Windows 电脑之间发送剪贴板文本或图片，使用 HTTPS、自签名证书指纹固定和双向设备令牌认证。

## 构建和运行

要求 Windows 10/11 x64 与 .NET 8 SDK：

```powershell
dotnet build .\src\LanClipboard\LanClipboard.csproj
dotnet run --project .\src\LanClipboard\LanClipboard.csproj
```

启动后不会出现浏览器或主窗口。请从 Windows 通知区域的托盘图标操作：

1. 接收端选择“生成配对码”。
2. 发起端选择“配对新设备”，输入接收端 IPv4、端口和配对码。
3. 选中文本后按 `Ctrl+Alt+F6`，或复制文本/图片后按 `Ctrl+Alt+F7`。
4. 按 `Ctrl+Alt+F8` 可切换默认目标设备。

发送图片有两种方式：复制图片或截图后使用“发送当前剪贴板”；也可以右键托盘图标选择“选择图片发送…”，直接选择 PNG/JPEG 文件。程序会验证图片并统一转为 PNG，转换后的大小不得超过 20 MB。

首次监听局域网端口时，Windows 防火墙可能请求专用网络访问许可。不要允许公用网络访问。

## 当前实现范围

- 原生 WinForms 托盘与对话框，无 WebView、无网页控制台
- Kestrel HTTPS 局域网服务
- 五分钟单次六位配对码与双向配对
- Windows DPAPI 令牌保护、证书指纹固定
- 文本和 PNG 图片收发、大小限制、频率限制和 24 小时进程内幂等
- 全局快捷键、剪贴板写入、系统托盘通知、暂停接收与撤销全部配对

详细产品边界见 `LAN-Clipboard-dev-plan.md`，固定 API 见 `LAN-Clipboard-dev-contract.md`。

## 本机双实例模拟

先退出正在运行的普通实例，然后执行：

```powershell
.\Start-LocalSimulation.ps1
```

也可以分别手动启动：

```powershell
.\src\LanClipboard\bin\Release\net8.0-windows\LanClipboard.exe --profile A --port 45832
.\src\LanClipboard\bin\Release\net8.0-windows\LanClipboard.exe --profile B --port 45833
```

模拟实例具有独立的设备 ID、证书、令牌、配对记录、端口和单实例锁。配置分别保存在：

```text
%LOCALAPPDATA%\LAN Clipboard\profiles\a\settings.json
%LOCALAPPDATA%\LAN Clipboard\profiles\b\settings.json
```

在实例 A 中生成配对码，然后在实例 B 中配对 `127.0.0.1:45832`；也可反向操作。一次配对即可双向发送。实例 A 使用 `Ctrl+Alt+F6/F7/F8`，实例 B 使用 `Ctrl+Alt+F9/F10/F11`，也可使用各自托盘菜单的“发送当前剪贴板”。
