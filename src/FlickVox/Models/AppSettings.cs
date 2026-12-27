namespace FlickVox.Models;

public enum SpeechDestination
{
    Me = 0,
    Call = 1
}

public sealed class AppSettings
{
    public string Theme { get; set; } = "Afterglow";
    public string ThemeMode { get; set; } = "System";
    public string VoiceId { get; set; } = "en_US-ryan-medium";
    public double Speed { get; set; } = 1;
    public float Volume { get; set; } = 0.85f;
    public int OutputDevice { get; set; } = -1;
    public int MeOutputDevice { get; set; } = -1;
    public int CallOutputDevice { get; set; } = -1;
    public string? CallOutputEndpointId { get; set; }
    public SpeechDestination Destination { get; set; } = SpeechDestination.Me;
    public string Hotkey { get; set; } = "Ctrl+Alt+T";
    public string SwitchHotkey { get; set; } = "Ctrl+Alt+M";
    public double OverlayLeft { get; set; } = double.NaN;
    public double OverlayTop { get; set; } = double.NaN;
    public double OverlayWidth { get; set; } = 520;
    public double OverlayHeight { get; set; } = 72;
    public bool PhrasePanelExpanded { get; set; } = true;
    public bool ShowSavedPhrases { get; set; } = true;
    public bool OverlayExpanded { get; set; }
    public bool UnifiedWindowMigrated { get; set; }
    public bool UnifiedExpanded { get; set; } = true;
    public double UnifiedLeft { get; set; } = double.NaN;
    public double UnifiedTop { get; set; } = double.NaN;
    public double UnifiedQuickWidth { get; set; } = 460;
    public double UnifiedQuickHeight { get; set; } = 64;
    public double UnifiedExpandedWidth { get; set; } = 460;
    public double UnifiedExpandedHeight { get; set; } = 420;
    public bool FirstSpeechConfirmed { get; set; }
    public bool OverflowUnlocked { get; set; }
    public bool OnboardingMigrationComplete { get; set; } = true;
    public bool FirstRunGuidanceDismissed { get; set; }
    public bool HideOverlayAfterSpeaking { get; set; } = true;
    public bool ShowOverGamePill { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool PersistHistory { get; set; }
    public double ComposerFontSize { get; set; } = 20;
    public string ComposerFont { get; set; } = "Figtree";
}

public sealed record VoiceDefinition(string Id, string DisplayName, long ApproximateBytes, string ModelUrl, string ConfigUrl)
{
    public override string ToString() => DisplayName.Replace(" ", " · ");
}

public sealed record SavedPhrase(Guid Id, string Name, string Text, string? Shortcut = null);
