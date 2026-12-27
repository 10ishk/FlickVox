using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace FlickVox.Services;

public sealed class HotkeyService : IDisposable
{
    const int WM_HOTKEY = 0x0312, MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4;
    const int SummonId = 7001;
    const int SwitchId = 7002;

    HwndSource? _source;
    string _current = "Ctrl+Alt+T";
    string _switchCurrent = "Ctrl+Alt+M";
    bool _registered;
    bool _switchRegistered;

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint handle, int id, int modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint handle, int id);

    public event EventHandler? Pressed;
    public event EventHandler? SwitchPressed;

    public string Current => _current;
    public string SwitchCurrent => _switchCurrent;
    public bool IsSwitchRegistered => _switchRegistered;
    public string? SwitchConflictMessage { get; private set; }

    public static bool IsValidShortcut(string shortcut) => TryParse(shortcut, out _, out _);

    public void Register(nint hwnd, string summonShortcut, string? switchShortcut = null)
    {
        _source = HwndSource.FromHwnd(hwnd) ?? throw new InvalidOperationException("Window handle is not available for hotkey registration.");
        _source.AddHook(WndProc);

        var summonReady = TryChange(summonShortcut) || (summonShortcut != "Ctrl+Alt+T" && TryChange("Ctrl+Alt+T"));
        if (!summonReady)
            throw new InvalidOperationException($"{summonShortcut} and the Ctrl+Alt+T fallback are in use by another application.");

        if (!string.IsNullOrWhiteSpace(switchShortcut))
        {
            if (!TryChangeSwitch(switchShortcut))
                SwitchConflictMessage = $"{switchShortcut} is already in use by another application.";
        }
    }

    public bool TryChange(string shortcut)
    {
        if (_source is null || !TryParse(shortcut, out var modifiers, out var key)) return false;
        if (shortcut.Equals(_switchCurrent, StringComparison.OrdinalIgnoreCase) && _switchRegistered) return false;
        if (shortcut.Equals(_current, StringComparison.OrdinalIgnoreCase) && _registered) return true;

        if (_registered) UnregisterHotKey(_source.Handle, SummonId);
        if (RegisterHotKey(_source.Handle, SummonId, modifiers, key))
        {
            _current = shortcut;
            _registered = true;
            return true;
        }
        if (_registered && TryParse(_current, out var oldModifiers, out var oldKey))
            _registered = RegisterHotKey(_source.Handle, SummonId, oldModifiers, oldKey);
        return false;
    }

    public bool TryChangeSwitch(string shortcut)
    {
        if (_source is null || !TryParse(shortcut, out var modifiers, out var key))
        {
            SwitchConflictMessage = $"Invalid shortcut {shortcut}. Use Ctrl or Alt plus a letter or F1–F12.";
            return false;
        }
        if (shortcut.Equals(_current, StringComparison.OrdinalIgnoreCase) && _registered)
        {
            SwitchConflictMessage = $"{shortcut} is already used by the summon shortcut.";
            return false;
        }
        if (shortcut.Equals(_switchCurrent, StringComparison.OrdinalIgnoreCase) && _switchRegistered)
        {
            SwitchConflictMessage = null;
            return true;
        }

        var hadPrevious = _switchRegistered;
        if (_switchRegistered) UnregisterHotKey(_source.Handle, SwitchId);
        if (RegisterHotKey(_source.Handle, SwitchId, modifiers, key))
        {
            _switchCurrent = shortcut;
            _switchRegistered = true;
            SwitchConflictMessage = null;
            return true;
        }

        _switchRegistered = false;
        if (hadPrevious && TryParse(_switchCurrent, out var oldModifiers, out var oldKey))
            _switchRegistered = RegisterHotKey(_source.Handle, SwitchId, oldModifiers, oldKey);

        SwitchConflictMessage = $"{shortcut} is already in use by another application.";
        return false;
    }

    static bool TryParse(string shortcut, out int modifiers, out uint key)
    {
        modifiers = 0; key = 0;
        var parts = shortcut.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        foreach (var part in parts[..^1])
            modifiers |= part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => MOD_CONTROL,
                "ALT" => MOD_ALT,
                "SHIFT" => MOD_SHIFT,
                _ => 0
            };
        var last = parts[^1].ToUpperInvariant();
        if (last.Length == 1 && last[0] is >= 'A' and <= 'Z') key = last[0];
        else if (last.StartsWith('F') && int.TryParse(last[1..], out var fn) && fn is >= 1 and <= 12) key = (uint)(0x70 + fn - 1);
        return key != 0 && (modifiers & (MOD_CONTROL | MOD_ALT)) != 0;
    }

    nint WndProc(nint handle, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (id == SummonId) { Pressed?.Invoke(this, EventArgs.Empty); handled = true; }
            else if (id == SwitchId) { SwitchPressed?.Invoke(this, EventArgs.Empty); handled = true; }
        }
        return 0;
    }

    public void Dispose()
    {
        if (_source is null) return;
        if (_registered) UnregisterHotKey(_source.Handle, SummonId);
        if (_switchRegistered) UnregisterHotKey(_source.Handle, SwitchId);
        _source.RemoveHook(WndProc);
    }
}
