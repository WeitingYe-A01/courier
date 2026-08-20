using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using LanClipboard.Infrastructure;
using LanClipboard.Models;
using LanClipboard.Security;

namespace LanClipboard.Network;

public sealed class LanClient(SettingsStore store, X509Certificate2 localCertificate)
{
    public async Task<PairedDevice> PairAsync(string host, int port, string code,
        CancellationToken cancellationToken = default)
    {
        string? observedFingerprint = null;
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
            {
                if (cert is null) return false;
                observedFingerprint = SecurityServices.Sha256Hex(cert.GetRawCertData());
                return true;
            }
        };
        using var client = CreateClient(handler, host, port);
        await WaitUntilReadyAsync(client, cancellationToken);
        var returnToken = SecurityServices.NewToken();
        var localHost = SecurityServices.LocalIpv4Addresses().FirstOrDefault()?.ToString() ?? "127.0.0.1";
        var request = new PairRequest(code,
            new DeviceDescriptor(store.Current.DeviceId, store.Current.DeviceName, localHost, store.Current.Port),
            SecurityServices.Sha256Hex(localCertificate.RawData), returnToken);
        using var response = await client.PostAsJsonAsync("api/v1/pair", request, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<PairResponse>(cancellationToken: cancellationToken);
        if (!response.IsSuccessStatusCode || result is null)
            throw new InvalidOperationException($"配对失败（HTTP {(int)response.StatusCode}）。");
        if (!string.Equals(observedFingerprint, Normalize(result.CertificateSha256), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("服务端证书与配对响应不一致。");

        var device = new PairedDevice
        {
            DeviceId = result.Device.DeviceId,
            DeviceName = result.Device.DeviceName,
            Host = host,
            Port = port,
            CertificateSha256 = observedFingerprint!,
            OutboundTokenProtected = Dpapi.Protect(result.AccessToken),
            InboundTokenSha256 = SecurityServices.Sha256Hex(returnToken),
            PairedAtUtc = DateTimeOffset.UtcNow
        };
        store.Update(s =>
        {
            s.Devices.RemoveAll(d => d.DeviceId == device.DeviceId);
            s.Devices.Add(device);
            s.DefaultTargetDeviceId ??= device.DeviceId;
        });
        return device;
    }

    public async Task SendAsync(PairedDevice target, App.ClipboardPayload payload,
        CancellationToken cancellationToken = default)
    {
        if (target.OutboundTokenProtected is null) throw new InvalidOperationException("目标设备没有发送凭据，请重新配对。");
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert is not null &&
                string.Equals(SecurityServices.Sha256Hex(cert.GetRawCertData()),
                    Normalize(target.CertificateSha256), StringComparison.OrdinalIgnoreCase)
        };
        using var client = CreateClient(handler, target.Host, target.Port);
        client.DefaultRequestHeaders.Authorization = new("Bearer", Dpapi.Unprotect(target.OutboundTokenProtected));
        var request = new ContentRequest(Guid.NewGuid(), DateTimeOffset.UtcNow, payload.Type,
            payload.Text, payload.ImageBytes is null ? null : Convert.ToBase64String(payload.ImageBytes));
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var response = await client.PostAsJsonAsync("api/v1/content", request, cancellationToken);
                if ((int)response.StatusCode == 422 && attempt == 0)
                {
                    await Task.Delay(500, cancellationToken);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"发送失败（HTTP {(int)response.StatusCode}）。");
                return;
            }
            catch (Exception ex) when (attempt == 0 && !cancellationToken.IsCancellationRequested &&
                                       ex is HttpRequestException or TaskCanceledException)
            {
                await Task.Delay(350, cancellationToken);
            }
        }
        throw new TimeoutException("发送在自动重试后仍然超时，请检查目标服务和网络。");
    }

    private static HttpClient CreateClient(HttpClientHandler handler, string host, int port) => new(handler)
    {
        BaseAddress = new Uri($"https://{host}:{port}/"),
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static async Task WaitUntilReadyAsync(HttpClient client, CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var probeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            probeTimeout.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                using var response = await client.GetAsync("api/v1/health", probeTimeout.Token);
                if (response.IsSuccessStatusCode) return;
                lastError = new HttpRequestException($"健康检查返回 HTTP {(int)response.StatusCode}。");
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                                       ex is HttpRequestException or TaskCanceledException)
            {
                lastError = ex;
            }
            await Task.Delay(300, cancellationToken);
        }
        throw new HttpRequestException("目标服务尚未就绪，请稍后重试。", lastError);
    }

    private static string Normalize(string value) => value.Replace(":", "").Trim().ToLowerInvariant();
}
