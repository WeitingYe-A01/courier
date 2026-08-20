using LanClipboard.Models;

namespace LanClipboard.App;

public sealed class ActivityLog
{
    private readonly object _gate = new();
    private readonly Queue<string> _sent = new();
    private readonly Queue<string> _received = new();
    private byte[]? _latestReceivedImage;
    private string _latestReceivedImageCaption = "暂无接收图片";
    private int _latestReceivedImageVersion;

    public event Action? Changed;

    public string SentText { get { lock (_gate) return string.Join(Environment.NewLine + Environment.NewLine, _sent); } }
    public string ReceivedText { get { lock (_gate) return string.Join(Environment.NewLine + Environment.NewLine, _received); } }

    public void RecordSent(string device, ClipboardPayload payload, bool succeeded, string? error = null) =>
        Add(_sent, Format(device, payload.Type, payload.Text, payload.ImageBytes?.Length,
            succeeded, error));

    public void RecordReceived(string device, ContentRequest request, byte[]? imageData,
        bool succeeded, string? error = null)
    {
        if (succeeded && request.Type == "image" && imageData is not null)
        {
            lock (_gate)
            {
                _latestReceivedImage = imageData.ToArray();
                _latestReceivedImageCaption =
                    $"最近接收：{DateTime.Now:HH:mm:ss} · {device} · {FormatBytes(imageData.Length)}";
                _latestReceivedImageVersion++;
            }
        }
        Add(_received, Format(device, request.Type, request.Text, imageData?.Length,
            succeeded, error));
    }

    public ReceivedImageSnapshot GetLatestReceivedImage()
    {
        lock (_gate)
            return new ReceivedImageSnapshot(_latestReceivedImageVersion,
                _latestReceivedImage?.ToArray(), _latestReceivedImageCaption);
    }

    private void Add(Queue<string> queue, string entry)
    {
        lock (_gate)
        {
            queue.Enqueue(entry);
            while (queue.Count > 50) queue.Dequeue();
        }
        Changed?.Invoke();
    }

    private static string Format(string device, string type, string? text, int? imageBytes,
        bool succeeded, string? error)
    {
        var header = $"[{DateTime.Now:HH:mm:ss}] {(succeeded ? "成功" : "失败")} · {device}";
        var content = type == "text"
            ? "文本：" + Preview(text ?? "")
            : $"图片：PNG，{FormatBytes(imageBytes ?? 0)}";
        return error is null ? $"{header}\n{content}" : $"{header}\n{content}\n原因：{error}";
    }

    private static string Preview(string value)
    {
        const int limit = 1000;
        return value.Length <= limit ? value : value[..limit] + "…（已截断）";
    }

    private static string FormatBytes(int bytes) => bytes < 1024
        ? $"{bytes} B"
        : bytes < 1024 * 1024 ? $"{bytes / 1024d:F1} KiB" : $"{bytes / 1024d / 1024d:F1} MiB";
}

public sealed record ReceivedImageSnapshot(int Version, byte[]? Bytes, string Caption);
