using System.Text.Json;
using LanClipboard.Models;
using LanClipboard.App;

namespace LanClipboard.Infrastructure;

public sealed class SettingsStore
{
    private readonly object _gate = new();
    private readonly string _path;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public AppSettings Current { get; private set; }

    public string ConfigPath => _path;

    public SettingsStore(LaunchOptions options)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LAN Clipboard");
        if (options.Profile is not null)
            directory = Path.Combine(directory, "profiles", options.Profile);
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "settings.json");
        Current = Load(options.Profile);
        if (options.Port is not null) Current.Port = options.Port.Value;
        Save();
    }

    public void Update(Action<AppSettings> update)
    {
        lock (_gate)
        {
            update(Current);
            SaveUnsafe();
        }
    }

    private AppSettings Load(string? profile)
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), JsonOptions)
                       ?? CreateDefault(profile);
        }
        catch
        {
            var backup = _path + ".invalid-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
            if (File.Exists(_path)) File.Move(_path, backup);
        }
        return CreateDefault(profile);
    }

    private static AppSettings CreateDefault(string? profile) => new()
    {
        DeviceName = profile is null ? Environment.MachineName : $"{Environment.MachineName}-{profile.ToUpperInvariant()}"
    };

    private void Save()
    {
        lock (_gate) SaveUnsafe();
    }

    private void SaveUnsafe()
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Current, JsonOptions));
        File.Move(temp, _path, true);
    }
}
