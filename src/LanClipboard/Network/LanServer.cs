using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LanClipboard.App;
using LanClipboard.Infrastructure;
using LanClipboard.Models;
using LanClipboard.Security;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace LanClipboard.Network;

public sealed class LanServer : IAsyncDisposable
{
    private readonly SettingsStore _store;
    private readonly PairingCodeService _pairing;
    private readonly DesktopBridge _desktop;
    private readonly ActivityLog _activity;
    private readonly X509Certificate2 _certificate;
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _seen = new();
    private readonly ConcurrentDictionary<Guid, Queue<DateTimeOffset>> _rates = new();
    private WebApplication? _app;

    public LanServer(SettingsStore store, PairingCodeService pairing, DesktopBridge desktop,
        X509Certificate2 certificate, ActivityLog activity)
    {
        _store = store;
        _pairing = pairing;
        _desktop = desktop;
        _certificate = certificate;
        _activity = activity;
    }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(LanServer).Assembly.FullName
        });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = 28 * 1024 * 1024;
            options.ListenAnyIP(_store.Current.Port, listen =>
            {
                listen.Protocols = HttpProtocols.Http1;
                listen.UseHttps(_certificate);
            });
        });
        _app = builder.Build();
        MapEndpoints(_app);
        await _app.StartAsync();
    }

    private void MapEndpoints(WebApplication app)
    {
        app.MapGet("/api/v1/health", () => Results.Ok(new
        {
            status = "ok",
            device_id = _store.Current.DeviceId,
            device_name = _store.Current.DeviceName,
            protocol_version = 1
        }));

        app.MapPost("/api/v1/pair", (PairRequest request, HttpContext context) =>
        {
            if (!_pairing.Consume(request.PairingCode))
                return Error(403, "PAIRING_CODE_INVALID", "配对码无效、已过期或尝试次数过多。");
            if (request.Device.DeviceId == Guid.Empty || !ValidToken(request.ReturnAccessToken) ||
                !ValidFingerprint(request.CertificateSha256))
                return Error(400, "INVALID_REQUEST", "设备信息或回程令牌无效。");

            var inboundToken = SecurityServices.NewToken();
            var remoteIp = context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? request.Device.Host;
            _store.Update(settings =>
            {
                var device = settings.Devices.FirstOrDefault(d => d.DeviceId == request.Device.DeviceId);
                if (device is null)
                {
                    device = new PairedDevice { DeviceId = request.Device.DeviceId };
                    settings.Devices.Add(device);
                }
                device.DeviceName = request.Device.DeviceName;
                device.Host = remoteIp;
                device.Port = request.Device.Port;
                device.CertificateSha256 = NormalizeFingerprint(request.CertificateSha256);
                device.OutboundTokenProtected = Dpapi.Protect(request.ReturnAccessToken);
                device.InboundTokenSha256 = SecurityServices.Sha256Hex(inboundToken);
                device.AllowReceive = true;
                device.PairedAtUtc = DateTimeOffset.UtcNow;
                settings.DefaultTargetDeviceId ??= device.DeviceId;
            });

            return Results.Ok(new PairResponse(LocalDescriptor(), CertificateFingerprint(), inboundToken));
        });

        app.MapPost("/api/v1/content", (ContentRequest request, HttpContext context) =>
        {
            var sender = Authenticate(context);
            if (sender is null) return Error(401, "AUTHENTICATION_FAILED", "设备令牌无效。");
            if (_store.Current.ReceivePaused || !sender.AllowReceive)
                return Error(423, "RECEIVE_PAUSED", "接收端当前已暂停接收。");
            if (!AllowRate(sender.DeviceId)) return Error(429, "RATE_LIMITED", "请求过于频繁。");
            if (request.MessageId == Guid.Empty) return Error(400, "INVALID_MESSAGE_ID", "消息 ID 无效。");
            if (Math.Abs((DateTimeOffset.UtcNow - request.SentAtUtc).TotalMinutes) > 10)
                return Error(400, "TIMESTAMP_OUT_OF_RANGE", "消息时间戳超出允许范围。");

            PurgeSeen();
            if (!_seen.TryAdd(request.MessageId, DateTimeOffset.UtcNow))
                return Results.Ok(new { message_id = request.MessageId, status = "duplicate" });

            byte[]? imageData = null;
            try
            {
                switch (request.Type)
                {
                    case "text" when request.Text is not null:
                        if (System.Text.Encoding.UTF8.GetByteCount(request.Text) > 1024 * 1024)
                        {
                            _seen.TryRemove(request.MessageId, out _);
                            return Error(413, "TEXT_TOO_LARGE", "文本超过 1 MB 限制。");
                        }
                        _desktop.SetText(request.Text);
                        break;
                    case "image" when request.ImageBase64 is not null:
                        byte[] bytes;
                        try { bytes = Convert.FromBase64String(request.ImageBase64); }
                        catch (FormatException)
                        {
                            _seen.TryRemove(request.MessageId, out _);
                            return Error(400, "INVALID_IMAGE", "图片编码无效。");
                        }
                        if (bytes.Length > 20 * 1024 * 1024)
                        {
                            _seen.TryRemove(request.MessageId, out _);
                            return Error(413, "IMAGE_TOO_LARGE", "图片超过 20 MB 限制。");
                        }
                        imageData = bytes;
                        _desktop.SetPng(bytes);
                        break;
                    default:
                        _seen.TryRemove(request.MessageId, out _);
                        return Error(415, "UNSUPPORTED_CONTENT_TYPE", "只接受 text 或 image。");
                }
                _activity.RecordReceived(sender.DeviceName, request, imageData, true);
            }
            catch (Exception ex)
            {
                _seen.TryRemove(request.MessageId, out _);
                _activity.RecordReceived(sender.DeviceName, request, imageData, false, ex.GetType().Name);
                return Error(422, "CLIPBOARD_WRITE_FAILED", "内容无法写入剪贴板。");
            }

            _store.Update(s =>
            {
                var d = s.Devices.First(x => x.DeviceId == sender.DeviceId);
                d.LastSeenUtc = DateTimeOffset.UtcNow;
            });
            _desktop.Notify("LAN Clipboard", $"已收到来自 {sender.DeviceName} 的{(request.Type == "text" ? "文本" : "图片")}，内容已复制到剪贴板。");
            return Results.Ok(new { message_id = request.MessageId, status = "accepted" });
        });
    }

    private PairedDevice? Authenticate(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[7..].Trim();
        if (token.Length < 32) return null;
        var hash = Convert.FromHexString(SecurityServices.Sha256Hex(token));
        foreach (var device in _store.Current.Devices.Where(d => d.InboundTokenSha256 is not null))
        {
            try
            {
                if (CryptographicOperations.FixedTimeEquals(hash,
                        Convert.FromHexString(device.InboundTokenSha256!))) return device;
            }
            catch (FormatException) { }
        }
        return null;
    }

    private bool AllowRate(Guid id)
    {
        var queue = _rates.GetOrAdd(id, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
            while (queue.Count > 0 && queue.Peek() < cutoff) queue.Dequeue();
            if (queue.Count >= 30) return false;
            queue.Enqueue(DateTimeOffset.UtcNow);
            return true;
        }
    }

    private void PurgeSeen()
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-24);
        foreach (var item in _seen.Where(x => x.Value < cutoff)) _seen.TryRemove(item.Key, out _);
    }

    private DeviceDescriptor LocalDescriptor() => new(_store.Current.DeviceId, _store.Current.DeviceName,
        SecurityServices.LocalIpv4Addresses().FirstOrDefault()?.ToString() ?? "127.0.0.1", _store.Current.Port);

    private string CertificateFingerprint() => SecurityServices.Sha256Hex(_certificate.RawData);
    private static string NormalizeFingerprint(string value) => value.Replace(":", "").Trim().ToLowerInvariant();
    private static bool ValidFingerprint(string value)
    {
        var normalized = NormalizeFingerprint(value);
        return normalized.Length == 64 && normalized.All(Uri.IsHexDigit);
    }

    private static bool ValidToken(string value)
    {
        try { return Convert.FromBase64String(value).Length >= 32; }
        catch (FormatException) { return false; }
    }
    private static IResult Error(int status, string code, string message) =>
        Results.Json(new ApiError(new ErrorBody(code, message)), statusCode: status);

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        _certificate.Dispose();
    }
}
