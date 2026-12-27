using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using FlickVox.Infrastructure;
using FlickVox.Models;
using FlickVox.Services;
using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using FontFamily = System.Windows.Media.FontFamily;
using MenuItem = System.Windows.Controls.MenuItem;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using Point = System.Windows.Point;
using Screen = System.Windows.Forms.Screen;
using Separator = System.Windows.Controls.Separator;
using TextBox = System.Windows.Controls.TextBox;

namespace FlickVox;

public partial class MainWindow : Window
{
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong32(nint hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] static extern nint GetWindowLongPtr64(nint hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLong")] static extern int SetWindowLong32(nint hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] static extern nint SetWindowLongPtr64(nint hWnd, int nIndex, nint dwNewLong);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint update);

    const int GWL_EXSTYLE = -20;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const int SW_SHOWNOACTIVATE = 4;
    static readonly nint HWND_TOPMOST = new(-1);
    static readonly nint HWND_NOTOPMOST = new(-2);
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_SHOWWINDOW = 0x0040;

    static nint GetExStyle(nint hwnd) => nint.Size == 8 ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE) : new nint(GetWindowLong32(hwnd, GWL_EXSTYLE));
    static void SetExStyle(nint hwnd, nint style)
    {
        if (nint.Size == 8) SetWindowLongPtr64(hwnd, GWL_EXSTYLE, style);
        else SetWindowLong32(hwnd, GWL_EXSTYLE, style.ToInt32());
    }

    readonly SettingsService _settings = new();
    readonly VoiceManager _voices = new();
    readonly AudioPlaybackService _audio = new();
    readonly PiperSpeechService _speech;
    readonly HotkeyService _hotkey = new();
    readonly HistoryService _history;
    readonly PhraseService _phrases = new();
    readonly DispatcherTimer _savePositionTimer = new() { Interval = TimeSpan.FromMilliseconds(275) };
    readonly DispatcherTimer _undoDeleteTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    readonly DispatcherTimer _tideTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };

    NotifyIcon? _tray;
    ContextMenu? _trayMenu;
    MenuItem? _trayStatusItem;
    MenuItem? _trayTypeItem;
    MenuItem? _trayStopItem;
    MenuItem? _trayRepeatItem;
    MenuItem? _trayQuickLinesItem;
    MenuItem? _trayMeItem;
    MenuItem? _trayCallItem;
    Window? _trayMenuHost;
    System.Drawing.Icon? _trayIcon;
    (TrayTaskbarMode Mode, TrayVisualState State)? _trayIconState;
    bool _overGamePillActive;
    Point _gripMouseDownPos;
    bool _gripPressed;
    bool _trayOpen;
    bool _trayFlippedUp;
    bool _busy;
    bool _exitRequested;
    bool _positionReady;
    bool _uiReady;
    int _speechVersion;
    int _historyCursor = -1;
    string _draftBeforeEcho = "";
    double _tideProgress;
    string _activeLine = "";
    string? _queuedLine;
    SpeechDestination? _queuedDestination;
    string _lastError = "";
    bool _lastErrorWasCallOutput;
    CapsuleState _state = CapsuleState.Idle;
    Guid? _editingPhraseId;
    SavedPhrase? _pendingDeletePhrase;

    enum CapsuleState { Idle, Typing, Preparing, LiveMe, LiveCall, Queued, Error, SetupNeeded }
    sealed record VoiceOption(VoiceDefinition Voice, string Label);

    sealed class QuickLineRow : INotifyPropertyChanged
    {
        public SavedPhrase Phrase { get; }
        public string Shortcut { get; }
        public string Display { get; }
        public string Tooltip { get; }
        public string AccessibleLabel { get; }
        public string EditAccessibleLabel { get; }
        public bool IsEditing { get; set; }
        public bool NotEditing => !IsEditing;
        string _draftText;
        public string DraftText
        {
            get => _draftText;
            set { _draftText = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DraftText))); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public QuickLineRow(SavedPhrase phrase, string shortcut, bool isEditing)
        {
            Phrase = phrase;
            Shortcut = shortcut;
            Display = phrase.Text.Replace('\r', ' ').Replace('\n', ' ');
            var keyHint = string.IsNullOrEmpty(shortcut) ? "" : $"Alt+{shortcut} · ";
            Tooltip = $"{keyHint}{phrase.Text}";
            AccessibleLabel = string.IsNullOrEmpty(shortcut) ? $"Speak {Display}" : $"Speak quick line {shortcut}: {Display}";
            EditAccessibleLabel = $"Edit quick line {Display}";
            IsEditing = isEditing;
            _draftText = phrase.Text;
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        MigrateWindowSettings();
        _speech = new PiperSpeechService(_voices, _audio, _settings);
        _speech.LastMessageChanged += () => Dispatcher.Invoke(RefreshJustSaid);
        _history = new HistoryService(_settings);
        _savePositionTimer.Tick += (_, _) => { _savePositionTimer.Stop(); SavePosition(); };
        _undoDeleteTimer.Tick += (_, _) => CommitPendingDelete();
        _tideTimer.Tick += TideTimerTick;

        TrayVoiceCombo.ItemsSource = VoiceManager.Voices.Select(v => new VoiceOption(v, VoiceLabel(v))).ToList();
        SelectCurrentVoice();
        TraySpeedSlider.Value = _settings.Current.Speed;
        TraySpeedValue.Text = $"{_settings.Current.Speed:F2}×";
        _phrases.Items.CollectionChanged += (_, _) => RefreshQuickLines();
        RefreshQuickLines();
        RefreshJustSaid();

        Topmost = _settings.Current.AlwaysOnTop;
        ApplyCapsuleWidth();
        ApplyComposerTypography();
        UpdateDestinationVisuals(announce: false);
        UpdateAddLineButtonText();
        _uiReady = true;

        Loaded += OnLoaded;
        LocationChanged += (_, _) =>
        {
            if (!_positionReady || !IsVisible) return;
            _savePositionTimer.Stop();
            _savePositionTimer.Start();
        };
        Closing += OnClosing;
    }

    static bool IsReducedMotion =>
        !(SystemParametersInfo(0x1042, 0, out var enabled, 0) && enabled != 0);

    static string VoiceLabel(VoiceDefinition voice)
    {
        var parts = voice.Id.Split('-');
        var quality = parts[^1] switch { "low" => "Fast", "high" => "Best", _ => "Balanced" };
        return $"{voice.DisplayName.Split(' ')[0]}, {quality.ToLowerInvariant()}";
    }

    double CapsuleWidth => Math.Clamp(_settings.Current.UnifiedQuickWidth, 320, 800);

    void ApplyCapsuleWidth()
    {
        var width = CapsuleWidth;
        Width = width + 16;
        CapsuleOuter.Width = width;
        TrayCard.Width = width;
        EchoPrimaryButton.MaxWidth = width * 0.70;
        EchoPrimaryButton.Width = width * 0.70;
        EchoSecondaryButton.MaxWidth = width * 0.60;
        EchoSecondaryButton.Width = width * 0.60;
        var compact = width < 420;
        DestinationButton.Padding = compact ? new Thickness(10, 0, 10, 0) : new Thickness(12, 0, 12, 0);
        SpeakButton.Padding = compact ? new Thickness(13, 0, 13, 0) : new Thickness(16, 0, 16, 0);
        ApplyComposerTypography();
        UpdateDestinationVisuals(announce: false);
        if (_state is CapsuleState.LiveMe or CapsuleState.LiveCall)
            UpdateLiveLabels();
    }

    void MigrateWindowSettings()
    {
        var settings = _settings.Current;
        if (settings.UnifiedWindowMigrated) return;
        settings.UnifiedLeft = settings.OverlayLeft;
        settings.UnifiedTop = settings.OverlayTop;
        if (settings.OverlayWidth is not (450 or 520 or 640))
            settings.UnifiedQuickWidth = Math.Clamp(settings.OverlayWidth, 320, 800);
        if (settings.OverlayHeight is not (72 or 80 or 112))
            settings.UnifiedQuickHeight = Math.Clamp(settings.OverlayHeight, 48, 168);
        settings.UnifiedWindowMigrated = true;
        _settings.Save();
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        PlaceCapsuleOnMonitor(Screen.FromHandle(GetForegroundWindow()));
        try
        {
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            _hotkey.Register(hwnd, _settings.Current.Hotkey, _settings.Current.SwitchHotkey);
            _hotkey.Pressed += (_, _) => ShowQuick();
            _hotkey.SwitchPressed += (_, _) => ToggleDestination(this, new RoutedEventArgs());
            RefreshHotkeyConflictBar();
        }
        catch (Exception ex)
        {
            SetErrorState(ex.Message, isCallOutput: false);
        }
        CreateTray();
        CheckReadiness();
        if (_settings.Current.UnifiedExpanded)
            SetTrayOpen(true, animate: false);
        Input.Focus();
    }

    void RefreshHotkeyConflictBar()
    {
        if (!string.IsNullOrEmpty(_hotkey.SwitchConflictMessage))
        {
            HotkeyConflictText.Text = _hotkey.SwitchConflictMessage;
            HotkeyConflictBar.Visibility = Visibility.Visible;
        }
        else
        {
            HotkeyConflictBar.Visibility = Visibility.Collapsed;
        }
    }

    void DismissConflictBar(object sender, RoutedEventArgs e)
    {
        HotkeyConflictBar.Visibility = Visibility.Collapsed;
        RefreshTrayIcon();
    }

    void CreateTray()
    {
        _tray = new NotifyIcon { Text = "FlickVox · Ready" };
        RefreshTrayIcon();

        _trayMenuHost = new Window
        {
            Width = 1,
            Height = 1,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = true,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            Topmost = true,
            Left = -32000,
            Top = -32000
        };
        _trayMenuHost.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(_trayMenuHost).Handle;
            if (h != 0) SetExStyle(h, new nint(GetExStyle(h).ToInt64() | 0x00000080)); // WS_EX_TOOLWINDOW
        };

        _trayMenu = new ContextMenu();
        AutomationProperties.SetName(_trayMenu, "FlickVox tray menu");

        _trayStatusItem = new MenuItem
        {
            Header = "Ready",
            FontWeight = FontWeights.Bold,
            FontSize = 13
        };
        _trayStatusItem.Click += (_, _) => FixProblemFromTray();

        _trayTypeItem = new MenuItem { Header = "Type a line", InputGestureText = _hotkey.Current };
        AutomationProperties.SetName(_trayTypeItem, "Type a line");
        _trayTypeItem.Click += (_, _) => ShowQuick();

        _trayStopItem = new MenuItem { Header = "Stop speaking", Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_trayStopItem, "Stop speaking");
        _trayStopItem.Click += (_, _) => StopSpeech();

        _trayRepeatItem = new MenuItem { Header = "Say that again" };
        AutomationProperties.SetName(_trayRepeatItem, "Say that again");
        _trayRepeatItem.Click += async (_, _) => await RepeatAsync();

        _trayQuickLinesItem = new MenuItem { Header = "Quick lines" };
        AutomationProperties.SetName(_trayQuickLinesItem, "Quick lines");

        _trayMeItem = new MenuItem { Header = "Only me" };
        AutomationProperties.SetName(_trayMeItem, "Speak only to you");
        _trayMeItem.Click += (_, _) => SetDestinationFromTray(SpeechDestination.Me);

        _trayCallItem = new MenuItem { Header = "My call" };
        AutomationProperties.SetName(_trayCallItem, "Speak so your call hears");
        _trayCallItem.Click += (_, _) => SetDestinationFromTray(SpeechDestination.Call);

        var settingsItem = new MenuItem { Header = "Settings" };
        AutomationProperties.SetName(settingsItem, "Settings");
        settingsItem.Click += (_, _) => OpenSettingsDialog("Sound");

        var quitItem = new MenuItem { Header = "Quit FlickVox" };
        AutomationProperties.SetName(quitItem, "Quit FlickVox");
        quitItem.Click += (_, _) =>
        {
            CommitPendingDelete();
            _exitRequested = true;
            _tray!.Visible = false;
            System.Windows.Application.Current.Shutdown();
        };

        _trayMenu.Items.Add(_trayStatusItem);
        _trayMenu.Items.Add(_trayTypeItem);
        _trayMenu.Items.Add(_trayStopItem);
        _trayMenu.Items.Add(_trayRepeatItem);
        _trayMenu.Items.Add(_trayQuickLinesItem);
        _trayMenu.Items.Add(new Separator());
        _trayMenu.Items.Add(_trayMeItem);
        _trayMenu.Items.Add(_trayCallItem);
        _trayMenu.Items.Add(new Separator());
        _trayMenu.Items.Add(settingsItem);
        _trayMenu.Items.Add(quitItem);
        _trayMenu.Closed += (_, _) => _trayMenuHost?.Hide();

        _tray.MouseUp += (_, e) =>
        {
            if (e.Button != System.Windows.Forms.MouseButtons.Right) return;
            ShowStyledTrayMenu();
        };
        _tray.DoubleClick += (_, _) => ShowQuick();
        SystemEvents.UserPreferenceChanged += OnWindowsAppearanceChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
    }

    void FixProblemFromTray()
    {
        if (!DependenciesReady() || !string.IsNullOrEmpty(_hotkey.SwitchConflictMessage) ||
            _state == CapsuleState.Error || (_settings.Current.Destination == SpeechDestination.Call &&
            !AudioPlaybackService.IsCallOutputAvailable(_settings.Current.CallOutputEndpointId)))
            OpenSettingsDialog("Sound");
        else
            ShowQuick();
    }

    void SetDestinationFromTray(SpeechDestination destination)
    {
        var needsCallSetup = destination == SpeechDestination.Call &&
                             !AudioPlaybackService.IsCallOutputAvailable(_settings.Current.CallOutputEndpointId);
        _settings.Current.Destination = destination;
        _settings.Save();
        UpdateDestinationVisuals(announce: true);
        RefreshTrayIcon();
        if (needsCallSetup)
            OpenSettingsDialog("Sound");
    }

    void PopulateTrayMenuState()
    {
        if (_trayMenu is null) return;
        _trayMenu.SetResourceReference(ContextMenu.BackgroundProperty, "Brush.Card");
        _trayMenu.SetResourceReference(ContextMenu.ForegroundProperty, "Brush.Ink");
        _trayMenu.SetResourceReference(ContextMenu.BorderBrushProperty, "Brush.Line");
        _trayMenu.BorderThickness = ThemeManager.IsHighContrast ? new Thickness(3) : new Thickness(1);

        foreach (var obj in _trayMenu.Items)
        {
            if (obj is MenuItem mi)
                mi.SetResourceReference(MenuItem.ForegroundProperty, "Brush.Ink");
        }

        var visualState = CurrentTrayVisualState();
        var hasProblem = visualState == TrayVisualState.Problem;
        var callNeedsSetup = visualState == TrayVisualState.Ready &&
            _settings.Current.Destination == SpeechDestination.Call &&
            !AudioPlaybackService.IsCallOutputAvailable(_settings.Current.CallOutputEndpointId);
        hasProblem |= callNeedsSetup;
        _trayStatusItem!.Header = visualState switch
        {
            TrayVisualState.Call => "Speaking to your call",
            TrayVisualState.Me => "Speaking only to you",
            TrayVisualState.Preparing => "Preparing…",
            TrayVisualState.Problem => "Problem — click to fix",
            _ when callNeedsSetup => "Choose a My call output",
            _ => "Ready"
        };
        _trayStatusItem.StaysOpenOnClick = !hasProblem;
        _trayStatusItem.Focusable = hasProblem;
        _trayStatusItem.IsHitTestVisible = hasProblem;
        if (hasProblem)
            _trayStatusItem.SetResourceReference(MenuItem.ForegroundProperty, "Brush.Error");
        else
            _trayStatusItem.SetResourceReference(MenuItem.ForegroundProperty, "Brush.Ink");
        AutomationProperties.SetName(_trayStatusItem, _trayStatusItem.Header?.ToString() ?? "Status");

        _trayTypeItem!.InputGestureText = _hotkey.Current;
        _trayStopItem!.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        if (_busy)
            _trayStopItem.SetResourceReference(MenuItem.BackgroundProperty, "Brush.Raised");
        else
            _trayStopItem.Background = System.Windows.Media.Brushes.Transparent;

        _trayRepeatItem!.IsEnabled = _speech.LastText is not null;

        _trayQuickLinesItem!.Items.Clear();
        var visibleLines = _phrases.Items
            .Where(p => _pendingDeletePhrase is null || p.Id != _pendingDeletePhrase.Id)
            .ToList();
        if (visibleLines.Count == 0)
        {
            _trayQuickLinesItem.Items.Add(new MenuItem { Header = "No saved lines yet", IsEnabled = false });
        }
        else
        {
            for (var i = 0; i < visibleLines.Count; i++)
            {
                var phrase = visibleLines[i];
                var text = phrase.Text.Replace('\r', ' ').Replace('\n', ' ');
                var prefix = i < 9 ? $"{i + 1}  " : "";
                var preview = text.Length > 34 ? text[..34] + "…" : text;
                var item = new MenuItem
                {
                    Header = $"{prefix}{preview}",
                    InputGestureText = i < 9 ? $"Alt+{i + 1}" : ""
                };
                AutomationProperties.SetName(item, $"Speak quick line {text}");
                item.Click += (_, _) => _ = SpeakAsync(phrase.Text);
                _trayQuickLinesItem.Items.Add(item);
            }
        }

        var isCall = _settings.Current.Destination == SpeechDestination.Call;
        var hc = ThemeManager.IsHighContrast;
        _trayMeItem!.InputGestureText = isCall ? "" : "✓";
        _trayCallItem!.InputGestureText = isCall ? "✓" : "";
        _trayMeItem.BorderThickness = !isCall && hc ? new Thickness(2) : new Thickness(0);
        _trayCallItem.BorderThickness = isCall && hc ? new Thickness(2) : new Thickness(0);
        _trayMeItem.SetResourceReference(MenuItem.BorderBrushProperty, "Brush.Focus");
        _trayCallItem.SetResourceReference(MenuItem.BorderBrushProperty, "Brush.Focus");
        if (isCall)
        {
            _trayMeItem.Background = System.Windows.Media.Brushes.Transparent;
            _trayCallItem.SetResourceReference(MenuItem.BackgroundProperty, "Brush.Raised");
        }
        else
        {
            _trayCallItem.Background = System.Windows.Media.Brushes.Transparent;
            _trayMeItem.SetResourceReference(MenuItem.BackgroundProperty, "Brush.Raised");
        }
    }

    void ShowStyledTrayMenu()
    {
        if (_trayMenu is null || _trayMenuHost is null) return;
        PopulateTrayMenuState();

        var cursor = System.Windows.Forms.Control.MousePosition;
        var dpi = VisualTreeHelper.GetDpi(this);
        var sx = dpi.DpiScaleX == 0 ? 1 : dpi.DpiScaleX;
        var sy = dpi.DpiScaleY == 0 ? 1 : dpi.DpiScaleY;
        _trayMenuHost.Left = cursor.X / sx;
        _trayMenuHost.Top = cursor.Y / sy;
        _trayMenuHost.Show();
        var hostHwnd = new WindowInteropHelper(_trayMenuHost).Handle;
        if (hostHwnd != 0) SetForegroundWindow(hostHwnd);
        _trayMenu.PlacementTarget = _trayMenuHost;
        _trayMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        _trayMenu.IsOpen = true;
    }

    enum TrayTaskbarMode { OnLight, OnDark, OnHighContrast }
    enum TrayVisualState { Ready, Preparing, Me, Call, Problem }

    TrayVisualState CurrentTrayVisualState() => _state switch
    {
        CapsuleState.Preparing => TrayVisualState.Preparing,
        CapsuleState.LiveMe => TrayVisualState.Me,
        CapsuleState.LiveCall => TrayVisualState.Call,
        CapsuleState.Error or CapsuleState.SetupNeeded => TrayVisualState.Problem,
        _ when !DependenciesReady() || !string.IsNullOrEmpty(_hotkey.SwitchConflictMessage) => TrayVisualState.Problem,
        _ => TrayVisualState.Ready
    };

    static TrayTaskbarMode SelectTrayMode(bool highContrast, bool systemUsesLightTheme) =>
        highContrast ? TrayTaskbarMode.OnHighContrast : systemUsesLightTheme ? TrayTaskbarMode.OnLight : TrayTaskbarMode.OnDark;

    static TrayTaskbarMode CurrentWindowsTrayMode()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        var light = key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        return SelectTrayMode(SystemParameters.HighContrast, light);
    }

    void RefreshTrayIcon()
    {
        if (_tray is null) return;
        var mode = CurrentWindowsTrayMode();
        var state = CurrentTrayVisualState();
        _tray.Text = state switch
        {
            TrayVisualState.Preparing => "FlickVox · Preparing…",
            TrayVisualState.Me => "FlickVox · Only you",
            TrayVisualState.Call => "FlickVox · Call hears this",
            TrayVisualState.Problem => "FlickVox · Problem",
            _ => "FlickVox · Ready"
        };
        if (_trayIconState == (mode, state)) return;
        var name = $"FlickVoxTray{mode}{state}.ico";
        var next = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", name));
        var previous = _trayIcon;
        _tray.Icon = next;
        _trayIcon = next;
        _trayIconState = (mode, state);
        _tray.Visible = true;
        previous?.Dispose();
    }

    void OnWindowsAppearanceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        QueueTrayIconRefresh();
        QueueStateRefresh();
    }

    void OnSystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            QueueTrayIconRefresh();
            QueueStateRefresh();
        }
    }

    void QueueTrayIconRefresh()
    {
        if (!_exitRequested && !Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
            Dispatcher.BeginInvoke(new Action(RefreshTrayIcon));
    }

    void QueueStateRefresh()
    {
        if (!_exitRequested && !Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SetCapsuleState(_state, animate: false);
                ApplyTrayThemeBorders();
            }));
    }

    void ApplyTrayThemeBorders()
    {
        TrayCard.BorderThickness = ThemeManager.IsHighContrast ? new Thickness(3) : new Thickness(1);
    }

    void SetNoActivateMode(bool noActivate)
    {
        ShowActivated = !noActivate;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        var style = GetExStyle(hwnd).ToInt64();
        var next = noActivate ? (style | WS_EX_NOACTIVATE) : (style & ~WS_EX_NOACTIVATE);
        SetExStyle(hwnd, new nint(next));
    }

    void ShowPassiveOverGamePill()
    {
        _overGamePillActive = true;
        LivePillLogo.Visibility = Visibility.Visible;
        SetNoActivateMode(true);
        CapsuleOuter.BeginAnimation(OpacityProperty, null);
        CapsuleOuter.Opacity = 1;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        SetNoActivateMode(true);
        ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        SetWindowPos(hwnd, Topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0,
            SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        ClampCapsuleToWorkingArea();
    }

    void ShowQuick()
    {
        _overGamePillActive = false;
        LivePillLogo.Visibility = Visibility.Collapsed;
        SetNoActivateMode(false);
        var foreground = Screen.FromHandle(GetForegroundWindow());
        if (!IsVisible)
        {
            PlaceCapsuleOnMonitor(foreground);
            CapsuleOuter.BeginAnimation(OpacityProperty, null);
            CapsuleOuter.Opacity = 1;
            Show();
        }
        ClampCapsuleToWorkingArea();
        Activate();
        Input.Focus();
    }

    void ToggleTrayButton(object sender, RoutedEventArgs e) => SetTrayOpen(!_trayOpen);

    void SetTrayOpen(bool open, bool animate = true, bool persist = true)
    {
        _trayOpen = open;
        if (!open)
        {
            _editingPhraseId = null;
            NewLineEditorCard.Visibility = Visibility.Collapsed;
            RefreshQuickLines();
        }
        else
        {
            HideEcho();
        }

        TrayChevronIcon.Data = (Geometry)FindResource(open ? "Icon.ChevronUp" : "Icon.ChevronDown");
        AutomationProperties.SetName(TrayToggleButton, open ? "Close quick lines and controls" : "Open quick lines and controls");

        var capScreenTop = Top + CapsuleWindowOffset.Y;
        _positionReady = false;

        if (!open)
        {
            UpperTrayHost.Visibility = Visibility.Collapsed;
            LowerTrayHost.Visibility = Visibility.Collapsed;
            _trayFlippedUp = false;
            UpdateLayout();
            Top = capScreenTop - CapsuleWindowOffset.Y;
        }
        else
        {
            ApplyTrayThemeBorders();
            var handle = new WindowInteropHelper(this).Handle;
            var area = handle != 0 ? Screen.FromHandle(handle).WorkingArea : Screen.FromHandle(GetForegroundWindow()).WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            var sy = dpi.DpiScaleY == 0 ? 1 : dpi.DpiScaleY;
            var workHeightDip = area.Height / sy;
            var capH = Math.Max(64, CapsuleOuter.ActualHeight > 0 ? CapsuleOuter.ActualHeight : 64);
            var maxTray = Math.Clamp(workHeightDip - capH - 36, 160, 340);
            TrayScroll.MaxHeight = maxTray;

            var flipUp = ShouldFlipTrayUpward(Math.Min(maxTray, 300));
            _trayFlippedUp = flipUp;
            if (flipUp)
            {
                LowerTrayHost.Content = null;
                LowerTrayHost.Visibility = Visibility.Collapsed;
                UpperTrayHost.Content = TrayCard;
                UpperTrayHost.Visibility = Visibility.Visible;
                TrayCard.RenderTransformOrigin = new Point(0.5, 1);
            }
            else
            {
                UpperTrayHost.Content = null;
                UpperTrayHost.Visibility = Visibility.Collapsed;
                LowerTrayHost.Content = TrayCard;
                LowerTrayHost.Visibility = Visibility.Visible;
                TrayCard.RenderTransformOrigin = new Point(0.5, 0);
            }
            UpdateLayout();
            Top = capScreenTop - CapsuleWindowOffset.Y;
            ClampCapsuleToWorkingArea();

            if (animate && !IsReducedMotion)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                TrayScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
                TrayCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
            }
        }

        _positionReady = true;
        if (persist)
        {
            _settings.Current.UnifiedExpanded = open;
            _settings.Save();
        }
    }

    void GripMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _gripPressed = true;
        _gripMouseDownPos = e.GetPosition(this);
    }

    void GripMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_gripPressed || e.LeftButton != MouseButtonState.Pressed)
        {
            _gripPressed = false;
            return;
        }
        var current = e.GetPosition(this);
        if ((current - _gripMouseDownPos).Length > 5)
        {
            _gripPressed = false;
            e.Handled = true;
            DragMove();
            ClampCapsuleToWorkingArea();
        }
    }

    void CapsuleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (IsInteractiveChild(e.OriginalSource as DependencyObject)) return;
        DragMove();
        ClampCapsuleToWorkingArea();
        e.Handled = true;
    }

    static bool IsInteractiveChild(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button or System.Windows.Controls.TextBox or System.Windows.Controls.Primitives.TextBoxBase)
                return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    Point CapsuleWindowOffset
    {
        get
        {
            var topOffset = 6.0;
            if (UpperTrayHost.Visibility == Visibility.Visible && UpperTrayHost.ActualHeight > 0)
                topOffset += UpperTrayHost.ActualHeight + 8;
            return new Point(8.0, topOffset);
        }
    }

    void PlaceCapsuleOnMonitor(Screen foreground)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var sx = dpi.DpiScaleX == 0 ? 1 : dpi.DpiScaleX;
        var sy = dpi.DpiScaleY == 0 ? 1 : dpi.DpiScaleY;
        var saved = _settings.Current;
        var capW = CapsuleWidth;
        var capH = Math.Max(64, CapsuleOuter.ActualHeight > 0 ? CapsuleOuter.ActualHeight : 64);

        var savedScreen = double.IsFinite(saved.UnifiedLeft) && double.IsFinite(saved.UnifiedTop)
            ? Screen.AllScreens.FirstOrDefault(s =>
            {
                var area = s.WorkingArea;
                return saved.UnifiedLeft * sx >= area.Left && saved.UnifiedLeft * sx < area.Right &&
                       saved.UnifiedTop * sy >= area.Top && saved.UnifiedTop * sy < area.Bottom;
            })
            : null;

        var area = (savedScreen ?? foreground).WorkingArea;
        var offset = CapsuleWindowOffset;
        _positionReady = false;

        var capLeft = savedScreen is not null
            ? Math.Clamp(saved.UnifiedLeft * sx, area.Left, Math.Max(area.Left, area.Right - capW * sx)) / sx
            : (area.Left + (area.Width - capW * sx) / 2) / sx;
        var capTop = savedScreen is not null
            ? Math.Clamp(saved.UnifiedTop * sy, area.Top, Math.Max(area.Top, area.Bottom - capH * sy)) / sy
            : (area.Bottom - capH * sy - area.Height * 0.12) / sy;

        Left = capLeft - offset.X;
        Top = capTop - offset.Y;
        _positionReady = true;
    }

    void ClampCapsuleToWorkingArea()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        var area = Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        var sx = dpi.DpiScaleX == 0 ? 1 : dpi.DpiScaleX;
        var sy = dpi.DpiScaleY == 0 ? 1 : dpi.DpiScaleY;

        var offset = CapsuleWindowOffset;
        var capW = CapsuleWidth;
        var capH = Math.Max(64, CapsuleOuter.ActualHeight > 0 ? CapsuleOuter.ActualHeight : 64);

        var capLeftPx = (Left + offset.X) * sx;
        var capTopPx = (Top + offset.Y) * sy;

        var clampedLeftPx = Math.Clamp(capLeftPx, area.Left, Math.Max(area.Left, area.Right - capW * sx));
        var minTopPx = _trayFlippedUp && UpperTrayHost.ActualHeight > 0
            ? area.Top + (UpperTrayHost.ActualHeight + 8) * sy
            : area.Top;
        var clampedTopPx = Math.Clamp(capTopPx, minTopPx, Math.Max(minTopPx, area.Bottom - capH * sy));

        _positionReady = false;
        Left = clampedLeftPx / sx - offset.X;
        Top = clampedTopPx / sy - offset.Y;
        _positionReady = true;

        _savePositionTimer.Stop();
        _savePositionTimer.Start();
    }

    bool ShouldFlipTrayUpward(double trayHeightDip = 320)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return false;
        var area = Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        var sy = dpi.DpiScaleY == 0 ? 1 : dpi.DpiScaleY;
        var offset = CapsuleWindowOffset;
        var capH = Math.Max(64, CapsuleOuter.ActualHeight > 0 ? CapsuleOuter.ActualHeight : 64);
        var capBottomPx = (Top + offset.Y + capH) * sy;
        return capBottomPx + trayHeightDip * sy + 12 * sy > area.Bottom;
    }

    void SavePosition()
    {
        if (!_positionReady || !double.IsFinite(Left) || !double.IsFinite(Top)) return;
        var offset = CapsuleWindowOffset;
        _settings.Current.UnifiedLeft = Left + offset.X;
        _settings.Current.UnifiedTop = Top + offset.Y;
        try { _settings.Save(); }
        catch (IOException ex) { System.Diagnostics.Trace.WriteLine($"Could not save FlickVox window position: {ex}"); }
        catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.WriteLine($"Could not save FlickVox window position: {ex}"); }
    }

    bool DependenciesReady() =>
        File.Exists(Path.Combine(AppDataPaths.Runtime, "piper", "piper.exe")) && _voices.IsInstalled(_settings.Current.VoiceId);

    void CheckReadiness()
    {
        if (!DependenciesReady())
        {
            SetCapsuleState(CapsuleState.SetupNeeded);
            return;
        }
        if (_state == CapsuleState.SetupNeeded)
            SetCapsuleState(string.IsNullOrEmpty(Input.Text) ? CapsuleState.Idle : CapsuleState.Typing);
        else if (!_busy && _state != CapsuleState.Error)
            SetCapsuleState(string.IsNullOrEmpty(Input.Text) ? CapsuleState.Idle : CapsuleState.Typing);
    }

    void ToggleDestination(object sender, RoutedEventArgs e)
    {
        _settings.Current.Destination = _settings.Current.Destination == SpeechDestination.Me
            ? SpeechDestination.Call
            : SpeechDestination.Me;
        _settings.Save();
        UpdateDestinationVisuals(announce: true);
    }

    void UpdateDestinationVisuals(bool announce)
    {
        var isCall = _settings.Current.Destination == SpeechDestination.Call;
        var compact = CapsuleWidth < 420;
        var fullName = isCall ? "My call" : "Only you";

        DestIcon.Data = (Geometry)FindResource(isCall ? "Icon.Call" : "Icon.Speaker");
        DestLabel.Text = compact ? (isCall ? "Call" : "You") : fullName;
        DestUnderline.SetResourceReference(Border.BackgroundProperty, isCall ? "Brush.Call" : "Brush.Me");

        DestinationButton.ToolTip = $"{fullName} · Switch ({_settings.Current.SwitchHotkey})";
        AutomationProperties.SetName(DestinationButton, $"{fullName}, switch destination");

        SpeakButton.SetResourceReference(Button.BackgroundProperty, isCall ? "Brush.Call" : "Brush.Me");
        SpeakButton.SetResourceReference(Button.ForegroundProperty, isCall ? "Brush.CallText" : "Brush.MeText");

        if (announce) Announce(fullName);
    }

    void UpdateLiveLabels()
    {
        var compact = CapsuleWidth < 420;
        var isCall = _state == CapsuleState.LiveCall;
        LiveDestinationText.Text = compact ? (isCall ? "Call" : "You") : (isCall ? "Call hears this" : "Only you");
    }

    void SetErrorState(string message, bool isCallOutput)
    {
        _lastError = message;
        _lastErrorWasCallOutput = isCallOutput;
        ErrorMessageText.Text = message;
        ErrorMessageText.ToolTip = message;
        ErrorFallbackButton.Visibility = isCallOutput ? Visibility.Visible : Visibility.Collapsed;
        ErrorFixButton.Content = DependenciesReady() ? "Sound settings" : "Get a voice";
        SetCapsuleState(CapsuleState.Error);
    }

    void SetCapsuleState(CapsuleState state, bool animate = true)
    {
        var changed = _state != state;
        _state = state;
        _busy = state is CapsuleState.Preparing or CapsuleState.LiveMe or CapsuleState.LiveCall;

        ComposerView.Visibility = state is CapsuleState.Idle or CapsuleState.Typing or CapsuleState.Queued
            ? Visibility.Visible : Visibility.Collapsed;
        PreparingView.Visibility = state == CapsuleState.Preparing ? Visibility.Visible : Visibility.Collapsed;
        LiveView.Visibility = state is CapsuleState.LiveMe or CapsuleState.LiveCall ? Visibility.Visible : Visibility.Collapsed;
        ErrorView.Visibility = state == CapsuleState.Error ? Visibility.Visible : Visibility.Collapsed;
        SetupView.Visibility = state == CapsuleState.SetupNeeded ? Visibility.Visible : Visibility.Collapsed;

        var hasQueued = !string.IsNullOrWhiteSpace(_queuedLine);
        QueuedBadge.Visibility = (state == CapsuleState.Queued || (ComposerView.Visibility == Visibility.Visible && hasQueued))
            ? Visibility.Visible : Visibility.Collapsed;
        if (hasQueued)
        {
            var destTag = _queuedDestination == SpeechDestination.Call ? "Call" : "Only you";
            QueuedBadgeText.Text = $"Next ({destTag}): {_queuedLine}";
            LiveQueuedText.Text = $"Next ({destTag}): {_queuedLine}";
        }

        var isLive = state is CapsuleState.LiveMe or CapsuleState.LiveCall;
        LiveQueueRow.Visibility = isLive && (!_overGamePillActive || hasQueued) ? Visibility.Visible : Visibility.Collapsed;
        QueueInputHost.Visibility = isLive && !_overGamePillActive && !hasQueued ? Visibility.Visible : Visibility.Collapsed;
        LiveQueuedText.Visibility = isLive && hasQueued ? Visibility.Visible : Visibility.Collapsed;

        var reduced = IsReducedMotion;
        TideTrackLayer.Visibility = isLive && !reduced ? Visibility.Visible : Visibility.Collapsed;
        TideFillLayer.Visibility = isLive && !reduced ? Visibility.Visible : Visibility.Collapsed;
        SteppedProgressTrack.Visibility = isLive && reduced ? Visibility.Visible : Visibility.Collapsed;
        UpdateShimmerAnimation(state == CapsuleState.Preparing && !reduced);

        if (isLive) _tideTimer.Start();
        else _tideTimer.Stop();

        var isLight = !ThemeManager.IsDark && !ThemeManager.IsHighContrast;
        var hc = ThemeManager.IsHighContrast;

        if (state == CapsuleState.Error)
        {
            CapsuleOuter.SetResourceReference(Border.BackgroundProperty, "Brush.Card");
            CapsuleOuter.SetResourceReference(Border.BorderBrushProperty, "Brush.Error");
            CapsuleOuter.BorderThickness = new Thickness(3);
        }
        else if (state == CapsuleState.LiveMe)
        {
            CapsuleOuter.SetResourceReference(Border.BackgroundProperty, reduced ? "Brush.Card" : "Brush.MeTrack");
            TideTrackLayer.SetResourceReference(Border.BackgroundProperty, "Brush.MeTrack");
            TideFillLayer.SetResourceReference(Border.BackgroundProperty, "Brush.MeFill");
            SteppedProgressFill.SetResourceReference(Border.BackgroundProperty, "Brush.Me");
            CapsuleOuter.SetResourceReference(Border.BorderBrushProperty, hc ? "Brush.Focus" : "Brush.Line");
            CapsuleOuter.BorderThickness = hc ? new Thickness(3) : new Thickness(0);

            var fgKey = reduced ? "Brush.Ink" : "Brush.MeText";
            LiveLineText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            LiveQueuedText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            LiveDestinationText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            QueueInput.SetResourceReference(TextBox.ForegroundProperty, fgKey);
            QueueInput.SetResourceReference(TextBox.CaretBrushProperty, fgKey);
            QueuePlaceholder.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            StopLiveButton.SetResourceReference(Button.BackgroundProperty, reduced ? "Brush.Raised" : "Brush.OnMeStopBg");
            StopLiveButton.SetResourceReference(Button.ForegroundProperty, reduced ? "Brush.Ink" : "Brush.OnMeStopFg");
            UpdateLiveLabels();
        }
        else if (state == CapsuleState.LiveCall)
        {
            CapsuleOuter.SetResourceReference(Border.BackgroundProperty, reduced ? "Brush.Card" : "Brush.CallTrack");
            TideTrackLayer.SetResourceReference(Border.BackgroundProperty, "Brush.CallTrack");
            TideFillLayer.SetResourceReference(Border.BackgroundProperty, "Brush.CallFill");
            SteppedProgressFill.SetResourceReference(Border.BackgroundProperty, "Brush.Call");
            CapsuleOuter.SetResourceReference(Border.BorderBrushProperty, hc ? "Brush.Focus" : "Brush.LiveCallOutline");
            CapsuleOuter.BorderThickness = hc ? new Thickness(3) : (isLight ? new Thickness(1) : new Thickness(0));

            var fgKey = reduced ? "Brush.Ink" : "Brush.CallText";
            LiveLineText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            LiveQueuedText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            LiveDestinationText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            QueueInput.SetResourceReference(TextBox.ForegroundProperty, fgKey);
            QueueInput.SetResourceReference(TextBox.CaretBrushProperty, fgKey);
            QueuePlaceholder.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            StopLiveButton.SetResourceReference(Button.BackgroundProperty, reduced ? "Brush.Raised" : "Brush.OnCallStopBg");
            StopLiveButton.SetResourceReference(Button.ForegroundProperty, reduced ? "Brush.Ink" : "Brush.OnCallStopFg");
            UpdateLiveLabels();
        }
        else
        {
            CapsuleOuter.SetResourceReference(Border.BackgroundProperty, "Brush.Card");
            CapsuleOuter.SetResourceReference(Border.BorderBrushProperty, "Brush.Line");
            CapsuleOuter.BorderThickness = hc ? new Thickness(3) : (isLight ? new Thickness(1) : new Thickness(0));
        }

        if (state == CapsuleState.Preparing)
            PreparingLineText.Text = _activeLine;
        if (isLive)
            LiveLineText.Text = _activeLine;

        UpdateTideClip();
        RefreshTrayIcon();

        if (changed)
        {
            if (animate && !reduced) AnimateInnerMorph();
            var announcement = state switch
            {
                CapsuleState.Idle => "Ready",
                CapsuleState.Typing => "Typing",
                CapsuleState.Preparing => "Getting voice ready",
                CapsuleState.LiveMe => "Speaking, only you",
                CapsuleState.LiveCall => "Speaking, call hears this",
                CapsuleState.Queued => "Next line queued",
                CapsuleState.Error => $"Error: {_lastError}",
                CapsuleState.SetupNeeded => "Voice setup needed",
                _ => ""
            };
            Announce(announcement);
        }
    }

    void Announce(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        LiveStatusAnnouncer.Text = text;
        var peer = UIElementAutomationPeer.FromElement(LiveStatusAnnouncer) ?? UIElementAutomationPeer.CreatePeerForElement(LiveStatusAnnouncer);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    void AnimateInnerMorph()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.985, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        CapsuleBody.BeginAnimation(OpacityProperty, new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(120)));
    }

    void UpdateShimmerAnimation(bool active)
    {
        ShimmerTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        if (!active)
        {
            ShimmerStrip.Visibility = Visibility.Collapsed;
            return;
        }
        ShimmerStrip.Visibility = Visibility.Visible;
        var width = Math.Max(320, CapsuleOuter.ActualWidth > 0 ? CapsuleOuter.ActualWidth : CapsuleWidth);
        ShimmerTranslate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-140, width + 40, TimeSpan.FromMilliseconds(1100)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    void CapsuleSurfaceSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTideClip();

    void SetTideProgress(double progress)
    {
        _tideProgress = Math.Clamp(progress, 0, 1);
        UpdateTideClip();
    }

    void UpdateTideClip()
    {
        var w = CapsuleOuter.ActualWidth > 0 ? CapsuleOuter.ActualWidth : CapsuleWidth;
        var h = CapsuleOuter.ActualHeight > 0 ? CapsuleOuter.ActualHeight : 64;
        if (IsReducedMotion)
        {
            var stepped = Math.Floor(_tideProgress * 10) / 10.0;
            var trackW = Math.Max(0, w - 40);
            SteppedProgressFill.Width = trackW * stepped;
        }
        else
        {
            TideClipRect.Rect = new Rect(0, 0, w * _tideProgress, h);
        }
    }

    async Task HideCapsuleWithExitAsync()
    {
        SavePosition();
        if (!IsVisible) return;
        if (!IsReducedMotion)
        {
            var tcs = new TaskCompletionSource();
            var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160));
            anim.Completed += (_, _) => tcs.TrySetResult();
            CapsuleOuter.BeginAnimation(OpacityProperty, anim);
            await tcs.Task;
        }
        Hide();
        CapsuleOuter.BeginAnimation(OpacityProperty, null);
        CapsuleOuter.Opacity = 1;
    }

    void SpeakClicked(object sender, RoutedEventArgs e) => _ = SpeakAsync(Input.Text);
    void StopClicked(object sender, RoutedEventArgs e) => StopSpeech();

    void TideTimerTick(object? sender, EventArgs e)
    {
        if (_state is not (CapsuleState.LiveMe or CapsuleState.LiveCall))
        {
            _tideTimer.Stop();
            return;
        }
        if (!_audio.IsPlaying) return;
        var (current, total) = _audio.GetPosition();
        if (total.TotalMilliseconds > 0)
            SetTideProgress(current.TotalMilliseconds / total.TotalMilliseconds);
    }

    void QueueInputChanged(object sender, TextChangedEventArgs e)
    {
        QueuePlaceholder.Visibility = string.IsNullOrEmpty(QueueInput.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    void QueueInputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            var next = QueueInput.Text.Trim();
            if (next.Length == 0) return;
            EnqueueLine(next, _settings.Current.Destination);
            QueueInput.Clear();
        }
    }

    void EnqueueLine(string text, SpeechDestination destinationSnapshot)
    {
        _queuedLine = text;
        _queuedDestination = destinationSnapshot;
        var destTag = destinationSnapshot == SpeechDestination.Call ? "Call" : "Only you";
        QueuedBadgeText.Text = $"Next ({destTag}): {_queuedLine}";
        LiveQueuedText.Text = $"Next ({destTag}): {_queuedLine}";
        if (_state is CapsuleState.LiveMe or CapsuleState.LiveCall)
        {
            QueueInputHost.Visibility = Visibility.Collapsed;
            LiveQueueRow.Visibility = Visibility.Visible;
            LiveQueuedText.Visibility = Visibility.Visible;
        }
        else
        {
            SetCapsuleState(CapsuleState.Queued);
        }
        Announce($"Queued next line for {destTag}");
    }

    void StopSpeech()
    {
        _tideTimer.Stop();
        var wasOverGamePill = _overGamePillActive;
        _overGamePillActive = false;
        LivePillLogo.Visibility = Visibility.Collapsed;
        SetNoActivateMode(false);
        _speechVersion++;
        _queuedLine = null;
        _queuedDestination = null;
        QueueInput.Clear();
        _speech.Stop();
        SetTideProgress(0);
        SetCapsuleState(DependenciesReady()
            ? (string.IsNullOrEmpty(Input.Text) ? CapsuleState.Idle : CapsuleState.Typing)
            : CapsuleState.SetupNeeded);
        if (wasOverGamePill) _ = HideCapsuleWithExitAsync();
    }

    Task SpeakAsync(string text) => SpeakAsync(text, _settings.Current.Destination);

    async Task SpeakAsync(string text, SpeechDestination destination)
    {
        if (!DependenciesReady())
        {
            SetCapsuleState(CapsuleState.SetupNeeded);
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;

        if (_busy)
        {
            EnqueueLine(text.Trim(), destination);
            if (!string.IsNullOrEmpty(Input.Text)) Input.Clear();
            return;
        }

        _activeLine = text.Trim();
        if (!TryResolveOutput(destination, out var outputDevice, out var callEndpointId)) return;
        var version = ++_speechVersion;

        var hideOnSubmit = !_trayOpen && _settings.Current.HideOverlayAfterSpeaking;
        var showOverGamePill = hideOnSubmit && _settings.Current.ShowOverGamePill;

        _history.Add(_activeLine);
        _historyCursor = -1;
        HideEcho();
        RefreshJustSaid();
        QueueInput.Clear();
        SetTideProgress(0);
        SetCapsuleState(CapsuleState.Preparing);

        if (hideOnSubmit)
        {
            SavePosition();
            Hide(); // Hand foreground focus back to the game/app underneath immediately.
            if (showOverGamePill)
                ShowPassiveOverGamePill();
        }

        try
        {
            await _speech.SpeakAsync(_activeLine, s => Dispatcher.Invoke(() =>
            {
                if (version != _speechVersion) return;
                if (s == "Speaking")
                {
                    SetCapsuleState(destination == SpeechDestination.Call ? CapsuleState.LiveCall : CapsuleState.LiveMe);
                }
                else if (s == "Ready")
                {
                    _tideTimer.Stop();
                    SetTideProgress(1);
                    if (!showOverGamePill && _queuedLine is null)
                        SetCapsuleState(string.IsNullOrEmpty(Input.Text) ? CapsuleState.Idle : CapsuleState.Typing);
                }
                else
                {
                    SetCapsuleState(CapsuleState.Preparing);
                }
            }), outputDevice, callEndpointId);

            if (version == _speechVersion)
            {
                _tideTimer.Stop();
                if (!_settings.Current.OverflowUnlocked)
                {
                    _settings.Current.OverflowUnlocked = true;
                    _settings.Save();
                }
                if (_queuedLine is { } next)
                {
                    var nextDest = _queuedDestination ?? _settings.Current.Destination;
                    _queuedLine = null;
                    _queuedDestination = null;
                    SetCapsuleState(CapsuleState.Idle, animate: false);
                    await SpeakAsync(next, nextDest);
                }
                else
                {
                    Input.Clear();
                    if (_overGamePillActive)
                    {
                        await Task.Delay(160);
                        if (version == _speechVersion && _overGamePillActive)
                        {
                            await HideCapsuleWithExitAsync();
                            _overGamePillActive = false;
                            LivePillLogo.Visibility = Visibility.Collapsed;
                            SetNoActivateMode(false);
                        }
                    }
                    SetCapsuleState(CapsuleState.Idle);
                }
            }
        }
        catch (OperationCanceledException)
        {
            _tideTimer.Stop();
            if (version == _speechVersion)
            {
                if (_overGamePillActive)
                {
                    _overGamePillActive = false;
                    LivePillLogo.Visibility = Visibility.Collapsed;
                    SetNoActivateMode(false);
                    await HideCapsuleWithExitAsync();
                }
                SetCapsuleState(string.IsNullOrEmpty(Input.Text) ? CapsuleState.Idle : CapsuleState.Typing);
            }
        }
        catch (Exception ex)
        {
            _tideTimer.Stop();
            if (version == _speechVersion)
            {
                _overGamePillActive = false;
                LivePillLogo.Visibility = Visibility.Collapsed;
                SetNoActivateMode(false);
                if (!IsVisible) ShowQuick();
                SetErrorState(ex.Message, isCallOutput: destination == SpeechDestination.Call);
            }
        }
    }

    async Task RepeatAsync()
    {
        if (_speech.LastText is null) return;
        if (_busy)
        {
            EnqueueLine(_speech.LastText, _settings.Current.Destination);
            return;
        }
        var destination = _settings.Current.Destination;
        _activeLine = _speech.LastText;
        if (!TryResolveOutput(destination, out var outputDevice, out var callEndpointId)) return;
        var version = ++_speechVersion;
        SetTideProgress(0);
        SetCapsuleState(CapsuleState.Preparing);
        try
        {
            await _speech.RepeatAsync(s => Dispatcher.Invoke(() =>
            {
                if (version != _speechVersion) return;
                if (s == "Speaking")
                    SetCapsuleState(destination == SpeechDestination.Call ? CapsuleState.LiveCall : CapsuleState.LiveMe);
                else if (s == "Ready")
                {
                    _tideTimer.Stop();
                    SetTideProgress(1);
                    SetCapsuleState(string.IsNullOrEmpty(Input.Text) ? CapsuleState.Idle : CapsuleState.Typing);
                }
                else
                    SetCapsuleState(CapsuleState.Preparing);
            }), outputDevice, callEndpointId);
            if (version == _speechVersion && _queuedLine is { } next)
            {
                var nextDestination = _queuedDestination ?? _settings.Current.Destination;
                _queuedLine = null;
                _queuedDestination = null;
                await SpeakAsync(next, nextDestination);
            }
        }
        catch (OperationCanceledException) { _tideTimer.Stop(); }
        catch (Exception ex) { _tideTimer.Stop(); if (version == _speechVersion) SetErrorState(ex.Message, destination == SpeechDestination.Call); }
    }

    bool TryResolveOutput(SpeechDestination destination, out int outputDevice, out string? callEndpointId)
    {
        outputDevice = _settings.Current.MeOutputDevice;
        callEndpointId = destination == SpeechDestination.Call ? _settings.Current.CallOutputEndpointId : null;
        if (destination == SpeechDestination.Me || AudioPlaybackService.IsCallOutputAvailable(callEndpointId))
            return true;

        if (!IsVisible || _overGamePillActive) ShowQuick();
        SetErrorState(AudioPlaybackService.CallOutputUnavailable, isCallOutput: true);
        return false;
    }

    void FallbackSpeakClicked(object sender, RoutedEventArgs e)
    {
        _settings.Current.Destination = SpeechDestination.Me;
        _settings.Save();
        UpdateDestinationVisuals(announce: true);
        var text = !string.IsNullOrWhiteSpace(_activeLine) ? _activeLine : Input.Text;
        _ = SpeakAsync(text);
    }

    void ErrorFixClicked(object sender, RoutedEventArgs e)
    {
        if (!DependenciesReady()) OpenSetupFromCapsule(sender, e);
        else OpenSettings(sender, e);
    }

    void DismissErrorClicked(object sender, RoutedEventArgs e)
    {
        SetCapsuleState(DependenciesReady()
            ? (string.IsNullOrEmpty(Input.Text) ? CapsuleState.Idle : CapsuleState.Typing)
            : CapsuleState.SetupNeeded);
        Input.Focus();
    }

    // Echo ghost lines
    void ShowEcho()
    {
        if (_trayOpen || _history.Items.Count == 0 || _historyCursor < 0)
        {
            HideEcho();
            return;
        }
        EchoPrimaryButton.Content = _history.Items[_historyCursor];
        if (_historyCursor + 1 < _history.Items.Count)
        {
            EchoSecondaryButton.Content = _history.Items[_historyCursor + 1];
            EchoSecondaryButton.Visibility = Visibility.Visible;
        }
        else
        {
            EchoSecondaryButton.Visibility = Visibility.Collapsed;
        }
        EchoSlot.Visibility = Visibility.Visible;
        if (!IsReducedMotion)
            EchoSlot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
    }

    void HideEcho()
    {
        EchoSlot.Visibility = Visibility.Collapsed;
        EchoSlot.BeginAnimation(OpacityProperty, null);
        EchoSlot.Opacity = 1;
    }

    void EchoLineClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Content: string text }) return;
        Input.Text = text;
        Input.CaretIndex = Input.Text.Length;
        HideEcho();
        Input.Focus();
    }

    // Quick lines & Inline Edit + 6s Undo
    void RefreshQuickLines()
    {
        var visible = _phrases.Items
            .Where(p => _pendingDeletePhrase is null || p.Id != _pendingDeletePhrase.Id)
            .ToList();

        QuickLinesList.ItemsSource = visible
            .Select((p, i) => new QuickLineRow(p, i < 9 ? (i + 1).ToString() : "", _editingPhraseId == p.Id))
            .ToList();

        QuickLinesEmpty.Visibility = visible.Count == 0 && NewLineEditorCard.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
    }

    void UpdateAddLineButtonText()
    {
        if (AddLineButton is null) return;
        AddLineButton.Content = string.IsNullOrWhiteSpace(Input.Text) ? "Add line" : "Save draft";
    }

    void RefreshJustSaid()
    {
        var last = _speech.LastText ?? _history.Items.FirstOrDefault();
        JustSaidText.Text = string.IsNullOrWhiteSpace(last) ? "Nothing spoken yet" : last;
        SayAgainButton.IsEnabled = _speech.LastText is not null;
        KeepJustSaidButton.IsEnabled = !string.IsNullOrWhiteSpace(last);
    }

    void PlayPhraseRow(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavedPhrase phrase }) return;
        Input.Text = phrase.Text;
        _ = SpeakAsync(phrase.Text);
    }

    void SaveOrAddLineClicked(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(Input.Text))
        {
            var text = Input.Text.Trim();
            _phrases.Add(ShortName(text), text);
            Announce("Saved quick line");
            return;
        }
        _editingPhraseId = null;
        RefreshQuickLines();
        NewLineInput.Text = "";
        NewLineEditorCard.Visibility = Visibility.Visible;
        QuickLinesEmpty.Visibility = Visibility.Collapsed;
        NewLineInput.Focus();
    }

    static string ShortName(string text) => text.Length > 40 ? text[..40] + "…" : text;

    void NewLineKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitNewLineClicked(sender, e);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelNewLineClicked(sender, e);
        }
    }

    void CommitNewLineClicked(object sender, RoutedEventArgs e)
    {
        var text = NewLineInput.Text.Trim();
        if (text.Length == 0)
        {
            CancelNewLineClicked(sender, e);
            return;
        }
        _phrases.Add(ShortName(text), text);
        NewLineEditorCard.Visibility = Visibility.Collapsed;
        RefreshQuickLines();
        Announce("Quick line saved");
    }

    void CancelNewLineClicked(object sender, RoutedEventArgs e)
    {
        NewLineEditorCard.Visibility = Visibility.Collapsed;
        RefreshQuickLines();
        Input.Focus();
    }

    void StartInlineEdit(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavedPhrase phrase }) return;
        NewLineEditorCard.Visibility = Visibility.Collapsed;
        _editingPhraseId = phrase.Id;
        RefreshQuickLines();
    }

    void InlineEditBoxLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box && box.IsVisible)
        {
            box.Focus();
            box.SelectAll();
        }
    }

    void InlineEditKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not TextBox { Tag: QuickLineRow row }) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitInlineEdit(row);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _editingPhraseId = null;
            RefreshQuickLines();
            Input.Focus();
        }
    }

    void SaveInlineEdit(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: QuickLineRow row }) CommitInlineEdit(row);
    }

    void CommitInlineEdit(QuickLineRow row)
    {
        var updated = row.DraftText.Trim();
        if (updated.Length == 0)
        {
            _editingPhraseId = null;
            RefreshQuickLines();
            return;
        }
        var oldNameWasAuto = row.Phrase.Name == row.Phrase.Text || row.Phrase.Name == ShortName(row.Phrase.Text);
        var nextName = oldNameWasAuto ? ShortName(updated) : row.Phrase.Name;
        _phrases.Update(row.Phrase, nextName, updated);
        _editingPhraseId = null;
        RefreshQuickLines();
        Announce("Line saved");
    }

    void CancelInlineEdit(object sender, RoutedEventArgs e)
    {
        _editingPhraseId = null;
        RefreshQuickLines();
        Input.Focus();
    }

    void DeleteInlinePhrase(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavedPhrase phrase }) return;
        CommitPendingDelete();
        _editingPhraseId = null;
        _pendingDeletePhrase = phrase;
        UndoText.Text = $"Removed \"{ShortName(phrase.Text)}\"";
        UndoBanner.Visibility = Visibility.Visible;
        _undoDeleteTimer.Stop();
        _undoDeleteTimer.Start();
        RefreshQuickLines();
        Announce("Line removed, Undo available for 6 seconds");
    }

    void UndoDeleteClicked(object sender, RoutedEventArgs e)
    {
        _undoDeleteTimer.Stop();
        _pendingDeletePhrase = null;
        UndoBanner.Visibility = Visibility.Collapsed;
        RefreshQuickLines();
        Announce("Restored quick line");
    }

    void CommitPendingDelete()
    {
        _undoDeleteTimer.Stop();
        if (_pendingDeletePhrase is { } pending)
        {
            _pendingDeletePhrase = null;
            UndoBanner.Visibility = Visibility.Collapsed;
            _phrases.Delete(pending);
        }
    }

    void SayAgainClicked(object sender, RoutedEventArgs e) => _ = RepeatAsync();

    void KeepJustSaidClicked(object sender, RoutedEventArgs e)
    {
        var last = _speech.LastText ?? _history.Items.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(last)) return;
        var text = last.Trim();
        _phrases.Add(ShortName(text), text);
        Announce("Kept as quick line");
    }

    void SelectCurrentVoice()
    {
        TrayVoiceCombo.SelectedItem = (TrayVoiceCombo.ItemsSource as IEnumerable<VoiceOption>)
            ?.FirstOrDefault(v => v.Voice.Id == _settings.Current.VoiceId);
    }

    void TrayVoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || TrayVoiceCombo.SelectedItem is not VoiceOption option) return;
        _settings.Current.VoiceId = option.Voice.Id;
        _settings.Save();
        CheckReadiness();
    }

    void TraySpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TraySpeedValue is null) return;
        TraySpeedValue.Text = $"{TraySpeedSlider.Value:F2}×";
        if (!_uiReady) return;
        _settings.Current.Speed = TraySpeedSlider.Value;
        _settings.Save();
    }

    void InputChanged(object sender, TextChangedEventArgs e)
    {
        if (InputPlaceholder is null) return;
        InputPlaceholder.Visibility = string.IsNullOrEmpty(Input.Text) ? Visibility.Visible : Visibility.Collapsed;
        UpdateAddLineButtonText();
        if (!_busy && _state is not (CapsuleState.Error or CapsuleState.SetupNeeded))
            SetCapsuleState(string.IsNullOrEmpty(Input.Text) ? CapsuleState.Idle : CapsuleState.Typing, animate: false);
    }

    void InputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down && _history.Items.Count > 0 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (_historyCursor < 0)
                _draftBeforeEcho = Input.Text;

            if (e.Key == Key.Up)
            {
                _historyCursor = Math.Clamp(_historyCursor + 1, 0, _history.Items.Count - 1);
                Input.Text = _history.Items[_historyCursor];
                Input.CaretIndex = Input.Text.Length;
                ShowEcho();
            }
            else
            {
                if (_historyCursor <= 0)
                {
                    _historyCursor = -1;
                    Input.Text = _draftBeforeEcho;
                    Input.CaretIndex = Input.Text.Length;
                    HideEcho();
                }
                else
                {
                    _historyCursor--;
                    Input.Text = _history.Items[_historyCursor];
                    Input.CaretIndex = Input.Text.Length;
                    ShowEcho();
                }
            }
            e.Handled = true;
        }
    }

    void WindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Enter && Input.IsKeyboardFocusWithin && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SpeakAsync(Input.Text);
            return;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            var digit = key is >= Key.D1 and <= Key.D9 ? (int)key - (int)Key.D1 + 1
                : key is >= Key.NumPad1 and <= Key.NumPad9 ? (int)key - (int)Key.NumPad1 + 1 : 0;
            var activePhrases = _phrases.Items
                .Where(p => _pendingDeletePhrase is null || p.Id != _pendingDeletePhrase.Id)
                .ToList();
            if (digit > 0 && digit <= activePhrases.Count)
            {
                e.Handled = true;
                Input.Text = activePhrases[digit - 1].Text;
                _ = SpeakAsync(Input.Text);
                return;
            }
        }
        if (key == Key.Escape)
        {
            if (_editingPhraseId is not null || NewLineEditorCard.Visibility == Visibility.Visible)
            {
                _editingPhraseId = null;
                NewLineEditorCard.Visibility = Visibility.Collapsed;
                RefreshQuickLines();
                Input.Focus();
            }
            else if (_trayOpen)
            {
                SetTrayOpen(false);
                Input.Focus();
            }
            else if (_busy) StopSpeech();
            else if (_state == CapsuleState.Error) DismissErrorClicked(sender, e);
            else _ = HideCapsuleWithExitAsync();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && key == Key.E)
        {
            SetTrayOpen(!_trayOpen);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && key == Key.S)
        {
            if (!string.IsNullOrWhiteSpace(Input.Text))
            {
                var text = Input.Text.Trim();
                _phrases.Add(ShortName(text), text);
                Announce("Saved quick line");
            }
            e.Handled = true;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && key == Key.R) { _ = RepeatAsync(); e.Handled = true; }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && key == Key.L)
        {
            Input.Clear();
            _historyCursor = -1;
            HideEcho();
            e.Handled = true;
        }
    }

    void OpenSetupFromCapsule(object sender, RoutedEventArgs e)
    {
        OpenSettingsDialog("Sound");
    }

    void OpenSettings(object sender, RoutedEventArgs e)
    {
        OpenSettingsDialog("Sound");
    }

    void OpenSettingsDialog(string initialTab)
    {
        new SettingsWindow(_settings, _voices, _hotkey, _history, _speech, initialTab) { Owner = this }.ShowDialog();
        _uiReady = false;
        SelectCurrentVoice();
        TraySpeedSlider.Value = _settings.Current.Speed;
        TraySpeedValue.Text = $"{_settings.Current.Speed:F2}×";
        _uiReady = true;
        UpdateDestinationVisuals(announce: false);
        RefreshHotkeyConflictBar();
        ApplyCapsuleWidth();
        ApplyComposerTypography();
        Topmost = _settings.Current.AlwaysOnTop;
        ClampCapsuleToWorkingArea();
        CheckReadiness();
        RefreshTrayIcon();
    }

    void ApplyComposerTypography()
    {
        var configured = Math.Clamp(_settings.Current.ComposerFontSize, 14, 40);
        var effective = CapsuleWidth < 380 ? Math.Min(configured, 16) : configured;
        Input.FontSize = effective;
        InputPlaceholder.FontSize = effective;
        var font = _settings.Current.ComposerFont switch
        {
            "Atkinson Hyperlegible" => (FontFamily)FindResource("Font.Accessible"),
            "System" => new FontFamily("Segoe UI Variable Text, Segoe UI"),
            _ => (FontFamily)FindResource("Font.UI")
        };
        Input.FontFamily = font;
        InputPlaceholder.FontFamily = font;
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        CommitPendingDelete();
        SavePosition();
        if (!_exitRequested)
        {
            e.Cancel = true;
            _ = HideCapsuleWithExitAsync();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        CommitPendingDelete();
        _savePositionTimer.Stop();
        _tideTimer.Stop();
        _speech.Dispose();
        SystemEvents.UserPreferenceChanged -= OnWindowsAppearanceChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        _trayMenuHost?.Close();
        _trayMenuHost = null;
        var tray = _tray;
        _tray = null;
        tray?.Dispose();
        _trayIcon?.Dispose();
        _hotkey.Dispose();
        _audio.Dispose();
        base.OnClosed(e);
    }
}
