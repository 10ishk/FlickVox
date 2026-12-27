using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Navigation;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using FlickVox.Infrastructure;
using FlickVox.Models;
using FlickVox.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace FlickVox;

public partial class SettingsWindow : Window
{
    readonly SettingsService _settings;
    readonly VoiceManager _voices;
    readonly PiperRuntimeManager _runtime = new();
    readonly HotkeyService _hotkey;
    readonly HistoryService? _history;
    readonly PiperSpeechService? _speech;
    readonly Dictionary<string, CancellationTokenSource> _downloads = new();
    readonly Dictionary<string, (double Progress, string? Error)> _voiceDownloadStates = new();
    bool _ready;
    readonly List<string?> _callEndpointIds = [];
    string _activeTab = "Sound";

    public sealed class VoiceRowModel : INotifyPropertyChanged
    {
        public VoiceDefinition Voice { get; }
        public string Title { get; }
        public string Subtitle { get; }
        public bool IsInstalled { get; }
        public bool IsInUse { get; }
        public bool CanUse => IsInstalled && !IsInUse;
        public bool CanRemove => IsInstalled && !IsInUse && !IsDownloading;
        public bool IsDownloading { get; }
        public double ProgressPercent { get; }
        public string ProgressLabel { get; }
        public string? ErrorMessage { get; }
        public bool HasError => !string.IsNullOrEmpty(ErrorMessage) && !IsDownloading && !IsInstalled;
        public bool CanGet => !IsInstalled && !IsDownloading && !HasError;
        public string PlayAccessibleName => $"Play sample of {Title}";
        public string UseAccessibleName => $"Use {Title}";
        public string RemoveAccessibleName => $"Remove {Title}";
        public string GetAccessibleName => $"Download {Title}";

        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

        public VoiceRowModel(VoiceDefinition voice, string title, string subtitle, bool installed, bool inUse, bool downloading, double progress, string? error)
        {
            Voice = voice;
            Title = title;
            Subtitle = subtitle;
            IsInstalled = installed;
            IsInUse = inUse;
            IsDownloading = downloading;
            ProgressPercent = Math.Clamp(progress * 100, 0, 100);
            ProgressLabel = $"Downloading · {progress:P0}";
            ErrorMessage = error;
        }
    }

    public sealed record PaletteOptionModel(
        string Name, Brush CardBg, Brush LabelInk, Brush Outline,
        Brush MeFill, Brush CallFill, Brush CallOutline,
        bool Selected, string AccessibleLabel);

    public SettingsWindow(
        SettingsService settings,
        VoiceManager voices,
        HotkeyService hotkey,
        HistoryService? history = null,
        PiperSpeechService? speech = null,
        string initialTab = "Sound")
    {
        InitializeComponent();
        _settings = settings;
        _voices = voices;
        _hotkey = hotkey;
        _history = history;
        _speech = speech;

        SourceInitialized += (_, _) => WindowBackdrop.ApplyDarkTitleBar(this);

        var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? typeof(App).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        AboutVersionText.Text = $"Version {version}";

        PopulateAudioDevices();
        SpeedSlider.Value = _settings.Current.Speed;
        VolumeSlider.Value = _settings.Current.Volume;
        SpeedValue.Text = $"{SpeedSlider.Value:F2}×";
        VolumeValue.Text = $"{VolumeSlider.Value:P0}";
        HideAfterToggle.IsChecked = _settings.Current.HideOverlayAfterSpeaking;
        OverGamePillToggle.IsChecked = _settings.Current.ShowOverGamePill;
        PersistHistoryToggle.IsChecked = _settings.Current.PersistHistory;

        AlwaysOnTopToggle.IsChecked = _settings.Current.AlwaysOnTop;
        CapsuleWidthSlider.Value = Math.Clamp(_settings.Current.UnifiedQuickWidth, 320, 800);
        CapsuleWidthValue.Text = $"{CapsuleWidthSlider.Value:F0} px";
        SummonHotkeyCombo.Text = hotkey.Current;
        SwitchHotkeyCombo.Text = _settings.Current.SwitchHotkey;
        if (!string.IsNullOrEmpty(hotkey.SwitchConflictMessage))
        {
            SwitchHotkeyError.Text = hotkey.SwitchConflictMessage;
            SwitchHotkeyError.Visibility = Visibility.Visible;
        }

        ComposerFontCombo.SelectedIndex = _settings.Current.ComposerFont switch
        {
            "Atkinson Hyperlegible" => 1,
            "System" => 2,
            _ => 0
        };
        ComposerSizeSlider.Value = Math.Clamp(_settings.Current.ComposerFontSize, 14, 40);
        ComposerSizeValue.Text = $"{ComposerSizeSlider.Value:F0} px";

        RefreshFirstRunChecklist();
        RefreshVoiceRows();
        RefreshLookTab();
        SelectTab(initialTab);
        _ready = true;
    }

    void PopulateAudioDevices()
    {
        MeOutputCombo.Items.Clear();
        CallOutputCombo.Items.Clear();
        MeOutputCombo.Items.Add("Default Windows output");
        _callEndpointIds.Clear();
        CallOutputCombo.Items.Add("Choose a call output");
        _callEndpointIds.Add(null);
        for (var i = 0; i < WaveOut.DeviceCount; i++)
        {
            var name = WaveOut.GetCapabilities(i).ProductName;
            MeOutputCombo.Items.Add(name);
        }
        using var enumerator = new MMDeviceEnumerator();
        foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (endpoint)
            {
                CallOutputCombo.Items.Add(endpoint.FriendlyName);
                _callEndpointIds.Add(endpoint.ID);
            }
        }
        MeOutputCombo.SelectedIndex = Math.Clamp(_settings.Current.MeOutputDevice + 1, 0, MeOutputCombo.Items.Count - 1);
        CallOutputCombo.SelectedIndex = Math.Max(0, _callEndpointIds.IndexOf(_settings.Current.CallOutputEndpointId));
    }

    void Save(Action<AppSettings> change)
    {
        if (!_ready) return;
        change(_settings.Current);
        _settings.Save();
    }

    void SelectTab(string tab)
    {
        _activeTab = tab is "Voices" or "Window" or "Look" ? tab : "Sound";
        SoundPanel.Visibility = _activeTab == "Sound" ? Visibility.Visible : Visibility.Collapsed;
        VoicesPanel.Visibility = _activeTab == "Voices" ? Visibility.Visible : Visibility.Collapsed;
        WindowPanel.Visibility = _activeTab == "Window" ? Visibility.Visible : Visibility.Collapsed;
        LookPanel.Visibility = _activeTab == "Look" ? Visibility.Visible : Visibility.Collapsed;

        UpdateTabButton(TabSound, _activeTab == "Sound");
        UpdateTabButton(TabVoices, _activeTab == "Voices");
        UpdateTabButton(TabWindow, _activeTab == "Window");
        UpdateTabButton(TabLook, _activeTab == "Look");
    }

    static void UpdateTabButton(Button button, bool active)
    {
        button.SetResourceReference(BackgroundProperty, active ? "Brush.Me" : "Brush.Raised");
        button.SetResourceReference(ForegroundProperty, active ? "Brush.MeText" : "Brush.Ink");
    }

    void TabClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tab }) SelectTab(tab);
    }

    void RefreshFirstRunChecklist()
    {
        var runtimeOk = _runtime.IsInstalled;
        var voiceOk = _voices.IsInstalled(_settings.Current.VoiceId);
        RuntimeStateText.Text = runtimeOk ? "Piper engine: installed" : "Piper engine: needed";
        DownloadPiperButton.IsEnabled = !runtimeOk;
        DownloadPiperButton.Content = runtimeOk ? "Installed" : "Download Piper";
        VoiceSetupStateText.Text = voiceOk
            ? $"Active voice: {VoiceManager.Voices.FirstOrDefault(v => v.Id == _settings.Current.VoiceId)?.DisplayName ?? _settings.Current.VoiceId}"
            : "Voice model: needed";
    }

    async void DownloadPiperClicked(object sender, RoutedEventArgs e)
    {
        DownloadPiperButton.IsEnabled = false;
        FirstRunStatusText.Visibility = Visibility.Visible;
        FirstRunStatusText.Text = "Downloading official Piper runtime…";
        try
        {
            await _runtime.InstallAsync(CancellationToken.None);
            FirstRunStatusText.Text = "Piper installed. Pick a voice on the Voices tab.";
        }
        catch (Exception ex)
        {
            FirstRunStatusText.Text = $"Piper setup failed: {ex.Message}";
        }
        RefreshFirstRunChecklist();
    }

    void GoToVoicesClicked(object sender, RoutedEventArgs e) => SelectTab("Voices");

    void MeOutputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MeOutputCombo.SelectedIndex < 0) return;
        Save(s =>
        {
            s.MeOutputDevice = MeOutputCombo.SelectedIndex - 1;
            if (s.Destination == SpeechDestination.Me) s.OutputDevice = s.MeOutputDevice;
        });
    }

    void CallOutputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CallOutputCombo.SelectedIndex < 0) return;
        Save(s =>
        {
            s.CallOutputEndpointId = _callEndpointIds[CallOutputCombo.SelectedIndex];
            s.CallOutputDevice = -1;
        });
    }

    async void TestMeClicked(object sender, RoutedEventArgs e) => await TestOutputAsync(_settings.Current.MeOutputDevice, "Just me");
    async void TestCallClicked(object sender, RoutedEventArgs e) =>
        await TestOutputAsync(-1, "My call", _settings.Current.CallOutputEndpointId ?? "");

    async Task TestOutputAsync(int deviceIndex, string label, string? callEndpointId = null)
    {
        if (_speech is null) return;
        AudioTestStatusText.Visibility = Visibility.Visible;
        if (callEndpointId is not null && !AudioPlaybackService.IsCallOutputAvailable(callEndpointId))
        {
            AudioTestStatusText.Text = AudioPlaybackService.CallOutputUnavailable;
            return;
        }
        if (!_runtime.IsInstalled || !_voices.IsInstalled(_settings.Current.VoiceId))
        {
            AudioTestStatusText.Text = "Download Piper and a voice first to test output.";
            return;
        }
        AudioTestStatusText.Text = $"Testing {label}…";
        try
        {
            await _speech.PreviewAsync($"Hello, this is FlickVox on {label}.", outputDevice: deviceIndex,
                callEndpointId: callEndpointId);
            AudioTestStatusText.Text = $"Playback completed on {label}.";
        }
        catch (Exception ex)
        {
            AudioTestStatusText.Text = $"{label} test failed: {ex.Message}";
        }
    }

    void SwitchHotkeyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && SwitchHotkeyCombo.SelectedItem is ComboBoxItem item)
            ApplySwitchHotkey(item.Content?.ToString() ?? "");
    }

    void SwitchHotkeyLostFocus(object sender, RoutedEventArgs e)
    {
        if (_ready) ApplySwitchHotkey(SwitchHotkeyCombo.Text);
    }

    void ApplySwitchHotkey(string value)
    {
        var candidate = value.Trim();
        if (_hotkey.TryChangeSwitch(candidate))
        {
            SwitchHotkeyError.Visibility = Visibility.Collapsed;
            Save(s => s.SwitchHotkey = candidate);
        }
        else
        {
            SwitchHotkeyError.Text = _hotkey.SwitchConflictMessage ?? $"Cannot use {candidate}.";
            SwitchHotkeyError.Visibility = Visibility.Visible;
            SwitchHotkeyCombo.Text = _hotkey.IsSwitchRegistered ? _hotkey.SwitchCurrent : _settings.Current.SwitchHotkey;
        }
    }

    void SpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SpeedValue is null) return;
        SpeedValue.Text = $"{SpeedSlider.Value:F2}×";
        Save(s => s.Speed = SpeedSlider.Value);
    }

    void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeValue is null) return;
        VolumeValue.Text = $"{VolumeSlider.Value:P0}";
        Save(s => s.Volume = (float)VolumeSlider.Value);
    }

    void HideAfterChanged(object sender, RoutedEventArgs e) => Save(s => s.HideOverlayAfterSpeaking = HideAfterToggle.IsChecked == true);
    void OverGamePillChanged(object sender, RoutedEventArgs e) => Save(s => s.ShowOverGamePill = OverGamePillToggle.IsChecked == true);

    void PersistHistoryChanged(object sender, RoutedEventArgs e)
    {
        Save(s => s.PersistHistory = PersistHistoryToggle.IsChecked == true);
        _history?.SaveIfEnabled();
    }

    // Voices tab
    void RefreshVoiceRows()
    {
        var models = VoiceManager.Voices.Select(v =>
        {
            var quality = v.Id.Split('-')[2];
            var qLabel = char.ToUpperInvariant(quality[0]) + quality[1..];
            var desc = quality switch { "low" => "Fastest, smallest", "medium" => "Balanced", _ => "Best quality" };
            var sizeMb = v.ApproximateBytes / 1024 / 1024;
            var installed = _voices.IsInstalled(v.Id);
            var downloading = _downloads.ContainsKey(v.Id);
            _voiceDownloadStates.TryGetValue(v.Id, out var dl);
            return new VoiceRowModel(
                v,
                $"{v.DisplayName.Split(' ')[0]}, {qLabel.ToLowerInvariant()}",
                $"{desc} · ~{sizeMb} MB",
                installed,
                installed && _settings.Current.VoiceId == v.Id,
                downloading,
                dl.Progress,
                dl.Error);
        }).ToList();

        RyanVoicesList.ItemsSource = models.Where(m => m.Voice.Id.Contains("-ryan-")).ToList();
        LessacVoicesList.ItemsSource = models.Where(m => m.Voice.Id.Contains("-lessac-")).ToList();
    }

    async void PlayVoiceClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: VoiceRowModel row } || _speech is null) return;
        VoiceFeedbackText.Visibility = Visibility.Visible;
        if (!_runtime.IsInstalled)
        {
            VoiceFeedbackText.Text = "Download Piper on the Sound tab first.";
            return;
        }
        var previousVoice = _settings.Current.VoiceId;
        _settings.Current.VoiceId = row.Voice.Id;
        VoiceFeedbackText.Text = $"Playing {row.Title}…";
        try
        {
            await _speech.PreviewAsync("Hello, this is a FlickVox voice sample.", outputDevice: _settings.Current.MeOutputDevice);
            VoiceFeedbackText.Text = $"Finished previewing {row.Title}.";
        }
        catch (Exception ex)
        {
            VoiceFeedbackText.Text = $"Preview failed: {ex.Message}";
        }
        finally
        {
            _settings.Current.VoiceId = previousVoice;
        }
    }

    void UseVoiceClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: VoiceRowModel row } || !row.IsInstalled) return;
        Save(s => s.VoiceId = row.Voice.Id);
        VoiceFeedbackText.Visibility = Visibility.Visible;
        VoiceFeedbackText.Text = $"{row.Title} is now active.";
        RefreshVoiceRows();
        RefreshFirstRunChecklist();
    }

    async void GetVoiceClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: VoiceRowModel row } || _downloads.ContainsKey(row.Voice.Id)) return;
        var cts = new CancellationTokenSource();
        _downloads[row.Voice.Id] = cts;
        _voiceDownloadStates[row.Voice.Id] = (0, null);
        RefreshVoiceRows();

        try
        {
            var progress = new Progress<double>(value =>
            {
                _voiceDownloadStates[row.Voice.Id] = (value, null);
                RefreshVoiceRows();
            });
            await _voices.DownloadAsync(row.Voice, progress, cts.Token);
            _voiceDownloadStates.Remove(row.Voice.Id);
            if (!_voices.IsInstalled(_settings.Current.VoiceId))
                Save(s => s.VoiceId = row.Voice.Id);
            VoiceFeedbackText.Visibility = Visibility.Visible;
            VoiceFeedbackText.Text = $"{row.Title} downloaded.";
        }
        catch (OperationCanceledException)
        {
            _voiceDownloadStates.Remove(row.Voice.Id);
            VoiceFeedbackText.Visibility = Visibility.Visible;
            VoiceFeedbackText.Text = $"Cancelled {row.Title} download.";
        }
        catch (Exception ex)
        {
            _voiceDownloadStates[row.Voice.Id] = (0, ex.Message);
        }
        finally
        {
            _downloads.Remove(row.Voice.Id);
            cts.Dispose();
            RefreshVoiceRows();
            RefreshFirstRunChecklist();
        }
    }

    void CancelVoiceDownloadClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: VoiceRowModel row } && _downloads.TryGetValue(row.Voice.Id, out var cts))
            cts.Cancel();
    }

    void RemoveVoiceClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: VoiceRowModel row } || row.IsInUse) return;
        var answer = MessageBox.Show(this,
            $"Remove {row.Title}? You will need to download it again to use it.",
            "Remove voice", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            File.Delete(_voices.ModelPath(row.Voice.Id));
            File.Delete(_voices.ModelPath(row.Voice.Id) + ".json");
            VoiceFeedbackText.Visibility = Visibility.Visible;
            VoiceFeedbackText.Text = $"{row.Title} removed.";
        }
        catch (Exception ex)
        {
            VoiceFeedbackText.Visibility = Visibility.Visible;
            VoiceFeedbackText.Text = $"Could not remove voice: {ex.Message}";
        }
        RefreshVoiceRows();
        RefreshFirstRunChecklist();
    }

    // Window tab
    void AlwaysOnTopChanged(object sender, RoutedEventArgs e) => Save(s => s.AlwaysOnTop = AlwaysOnTopToggle.IsChecked == true);

    void CapsuleWidthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CapsuleWidthValue is null) return;
        CapsuleWidthValue.Text = $"{CapsuleWidthSlider.Value:F0} px";
        Save(s => s.UnifiedQuickWidth = CapsuleWidthSlider.Value);
    }

    void ResetWindowPositionClicked(object sender, RoutedEventArgs e)
    {
        Save(s => { s.UnifiedLeft = double.NaN; s.UnifiedTop = double.NaN; });
    }

    void SummonHotkeyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && SummonHotkeyCombo.SelectedItem is ComboBoxItem item)
            ApplySummonHotkey(item.Content?.ToString() ?? "");
    }

    void SummonHotkeyLostFocus(object sender, RoutedEventArgs e)
    {
        if (_ready) ApplySummonHotkey(SummonHotkeyCombo.Text);
    }

    void ApplySummonHotkey(string value)
    {
        if (_hotkey.TryChange(value))
        {
            Save(s => s.Hotkey = value);
            SummonHotkeyError.Visibility = Visibility.Collapsed;
        }
        else
        {
            SummonHotkeyError.Text = $"Cannot use {value}. It may be invalid or already registered. {_hotkey.Current} remains active.";
            SummonHotkeyError.Visibility = Visibility.Visible;
            SummonHotkeyCombo.Text = _hotkey.Current;
        }
    }

    void ComposerFontChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        Save(s => s.ComposerFont = ComposerFontCombo.SelectedIndex switch
        {
            1 => "Atkinson Hyperlegible",
            2 => "System",
            _ => "Figtree"
        });
    }

    void ComposerSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ComposerSizeValue is null) return;
        ComposerSizeValue.Text = $"{ComposerSizeSlider.Value:F0} px";
        Save(s => s.ComposerFontSize = ComposerSizeSlider.Value);
    }

    // Look tab
    void RefreshLookTab()
    {
        var currentMode = ThemeManager.NormalizeMode(_settings.Current.ThemeMode);
        UpdateModeButton(ModeSystemButton, currentMode == "System");
        UpdateModeButton(ModeLightButton, currentMode == "Light");
        UpdateModeButton(ModeDarkButton, currentMode == "Dark");

        var currentPalette = ThemeManager.NormalizePalette(_settings.Current.Theme);
        var darkPreview = currentMode switch { "Light" => false, "Dark" => true, _ => ThemeManager.IsDark };

        PalettePreviews.ItemsSource = ThemeManager.Palettes.Select(name =>
        {
            var p = ThemeManager.Preview(name, darkPreview);
            var selected = string.Equals(currentPalette, name, StringComparison.OrdinalIgnoreCase);

            var meFill = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(p.Me, 0.0), new(p.MeEnd, 0.6), new(p.MeTrack, 0.6), new(p.MeTrack, 1.0)
                },
                new System.Windows.Point(0, 0.5), new System.Windows.Point(1, 0.5));

            var callFill = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(p.Call, 0.0), new(p.CallEnd, 0.6), new(p.CallTrack, 0.6), new(p.CallTrack, 1.0)
                },
                new System.Windows.Point(0, 0.5), new System.Windows.Point(1, 0.5));

            return new PaletteOptionModel(
                name,
                new SolidColorBrush(p.Bg),
                new SolidColorBrush(p.Ink),
                selected ? (Brush)FindResource("Brush.Focus") : new SolidColorBrush(p.Line),
                meFill,
                callFill,
                darkPreview ? Brushes.Transparent : new SolidColorBrush(p.Line),
                selected,
                $"{name} palette{(selected ? ", selected" : "")}");
        }).ToList();
    }

    static void UpdateModeButton(Button button, bool active)
    {
        button.SetResourceReference(BackgroundProperty, active ? "Brush.Me" : "Brush.Raised");
        button.SetResourceReference(ForegroundProperty, active ? "Brush.MeText" : "Brush.Ink");
    }

    void PickModeClicked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not Button { Tag: string mode }) return;
        Save(s => s.ThemeMode = mode);
        ThemeManager.SetTheme(_settings.Current.Theme, mode);
        RefreshLookTab();
    }

    void PickPaletteClicked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not Button { Tag: string palette }) return;
        Save(s => s.Theme = palette);
        ThemeManager.SetTheme(palette, _settings.Current.ThemeMode);
        RefreshLookTab();
    }

    void WindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    void CloseClicked(object sender, RoutedEventArgs e) => Close();

    void OpenExternalLink(object sender, RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not open link", MessageBoxButton.OK, MessageBoxImage.Warning); }
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        foreach (var cts in _downloads.Values.ToList())
        {
            cts.Cancel();
            cts.Dispose();
        }
        _downloads.Clear();
        base.OnClosed(e);
    }
}
