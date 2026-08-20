namespace LanClipboard.App;

public sealed record LaunchOptions(string? Profile, int? Port)
{
    public bool IsSimulation => Profile is not null;
    public string InstanceKey => Profile ?? "default";
    public string DisplaySuffix => Profile is null ? "" : $" [{Profile}]";

    public static LaunchOptions Parse(string[] args)
    {
        string? profile = null;
        int? port = null;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index].ToLowerInvariant())
            {
                case "--profile":
                    if (++index >= args.Length) throw new ArgumentException("--profile 缺少名称。");
                    profile = NormalizeProfile(args[index]);
                    break;
                case "--port":
                    if (++index >= args.Length || !int.TryParse(args[index], out var parsed) ||
                        parsed is < 1 or > 65535)
                        throw new ArgumentException("--port 必须是 1 到 65535 之间的整数。");
                    port = parsed;
                    break;
                default:
                    throw new ArgumentException($"不支持的启动参数：{args[index]}");
            }
        }

        if (port is not null && profile is null)
            throw new ArgumentException("--port 只能与 --profile 一起用于本机模拟。");
        return new LaunchOptions(profile, port);
    }

    private static string NormalizeProfile(string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        if (normalized.Length is < 1 or > 32 ||
            normalized.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            throw new ArgumentException("profile 只能包含 1–32 个英文字母、数字、连字符或下划线。");
        return normalized;
    }
}
