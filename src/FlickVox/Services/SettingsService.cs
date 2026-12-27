using System.Text.Json;
using System.Text.Json.Serialization;
using FlickVox.Models;
using FlickVox.Infrastructure;

namespace FlickVox.Services;

public sealed class SettingsService
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private readonly string _path;
    public AppSettings Current { get; private set; } = new();

    public SettingsService(string? dataRoot = null)
    {
        var root = dataRoot ?? AppDataPaths.Root;
        Directory.CreateDirectory(root);
        _path = Path.Combine(root, "settings.json");
        Load();
    }

    public void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var json = File.ReadAllText(_path);
            Current = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new();
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var dirty = false;

            // Every pre-existing settings file predates the completed onboarding rollout,
            // including files written by development builds with a provisional unlock flag.
            if (!root.TryGetProperty(nameof(AppSettings.OnboardingMigrationComplete), out _))
            {
                Current.OverflowUnlocked = true;
                Current.OnboardingMigrationComplete = true;
                dirty = true;
            }

            // Map every legacy saved theme value (MidnightViolet, SignalGreen, Ember, Ocean,
            // NeonRose, Paper, BlushPink, HighContrast, System, etc.) to Afterglow + System.
            var normalizedPalette = ThemeManager.NormalizePalette(Current.Theme);
            if (!string.Equals(Current.Theme, normalizedPalette, StringComparison.Ordinal))
            {
                Current.Theme = normalizedPalette;
                dirty = true;
            }
            if (!root.TryGetProperty(nameof(AppSettings.ThemeMode), out _))
            {
                Current.ThemeMode = ThemeManager.DefaultMode;
                dirty = true;
            }
            else
            {
                var normalizedMode = ThemeManager.NormalizeMode(Current.ThemeMode);
                if (!string.Equals(Current.ThemeMode, normalizedMode, StringComparison.Ordinal))
                {
                    Current.ThemeMode = normalizedMode;
                    dirty = true;
                }
            }

            if (string.Equals(Current.ComposerFont, "Inter", StringComparison.OrdinalIgnoreCase))
            {
                Current.ComposerFont = "Figtree";
                dirty = true;
            }

            if (!root.TryGetProperty(nameof(AppSettings.MeOutputDevice), out _))
            {
                Current.MeOutputDevice = Current.OutputDevice;
                dirty = true;
            }
            if (!root.TryGetProperty(nameof(AppSettings.CallOutputDevice), out _))
            {
                Current.CallOutputDevice = Current.OutputDevice;
                dirty = true;
            }
            if (!root.TryGetProperty(nameof(AppSettings.ShowOverGamePill), out _))
            {
                Current.ShowOverGamePill = true;
                dirty = true;
            }

            if (dirty) Save();
        }
        catch (JsonException)
        {
            // Keep the unreadable original available for recovery before future saves replace it.
            if (File.Exists(_path))
            {
                var backup = _path + ".invalid-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
                File.Copy(_path, backup);
            }
            Current = new();
        }
    }

    public void Save()
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Current, JsonOptions));
        File.Move(temp, _path, true);
    }
}
