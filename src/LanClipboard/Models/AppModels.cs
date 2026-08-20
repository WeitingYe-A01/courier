using System.Text.Json.Serialization;

namespace LanClipboard.Models;

public sealed class AppSettings
{
    public Guid DeviceId { get; set; } = Guid.NewGuid();
    public string DeviceName { get; set; } = Environment.MachineName;
    public int Port { get; set; } = 45832;
    public bool ReceivePaused { get; set; }
    public bool ShowNotifications { get; set; } = true;
    public Guid? DefaultTargetDeviceId { get; set; }
    public List<PairedDevice> Devices { get; set; } = [];
}

public sealed class PairedDevice
{
    public Guid DeviceId { get; set; }
    public string DeviceName { get; set; } = "Unknown";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 45832;
    public string CertificateSha256 { get; set; } = "";
    public string? OutboundTokenProtected { get; set; }
    public string? InboundTokenSha256 { get; set; }
    public bool AllowReceive { get; set; } = true;
    public DateTimeOffset PairedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSeenUtc { get; set; }
}

public sealed record DeviceDescriptor(
    [property: JsonPropertyName("device_id")] Guid DeviceId,
    [property: JsonPropertyName("device_name")] string DeviceName,
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("port")] int Port);

public sealed record PairRequest(
    [property: JsonPropertyName("pairing_code")] string PairingCode,
    [property: JsonPropertyName("device")] DeviceDescriptor Device,
    [property: JsonPropertyName("certificate_sha256")] string CertificateSha256,
    [property: JsonPropertyName("return_access_token")] string ReturnAccessToken);

public sealed record PairResponse(
    [property: JsonPropertyName("device")] DeviceDescriptor Device,
    [property: JsonPropertyName("certificate_sha256")] string CertificateSha256,
    [property: JsonPropertyName("access_token")] string AccessToken);

public sealed record ContentRequest(
    [property: JsonPropertyName("message_id")] Guid MessageId,
    [property: JsonPropertyName("sent_at_utc")] DateTimeOffset SentAtUtc,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("image_base64")] string? ImageBase64);

public sealed record ApiError(
    [property: JsonPropertyName("error")] ErrorBody Error);

public sealed record ErrorBody(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);
