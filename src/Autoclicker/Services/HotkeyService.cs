using System.Runtime.InteropServices;
using System.Windows.Interop;
using Autoclicker.Core;

namespace Autoclicker.Services;

public sealed class HotkeyService : IDisposable
{
    private readonly HwndSource source;
    private readonly Action<HotkeyAction> callback;
    private readonly Dictionary<int, (HotkeyAction Action, HotkeyBinding Binding)> registrations = [];
    private int nextId = 100;
    private bool disposed;

    public HotkeyService(HwndSource source, Action<HotkeyAction> callback)
    {
        this.source = source;
        this.callback = callback;
        source.AddHook(WindowProcedure);
    }

    public bool TryApply(HotkeySettings settings, out string error)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!settings.IsValid) { error = "Hotkeys are invalid or duplicated."; return false; }
        var staged = new Dictionary<int, (HotkeyAction Action, HotkeyBinding Binding)>();
        foreach (var (action, binding) in settings.Entries().Where(x => !x.Binding.IsEmpty))
        {
            var existing = registrations.FirstOrDefault(x => x.Value.Binding == binding);
            if (existing.Key != 0) { staged.Add(existing.Key, (action, binding)); continue; }
            // Reuse a free application ID rather than accumulating registrations.
            while (registrations.ContainsKey(nextId) || staged.ContainsKey(nextId))
                nextId = nextId >= 0xBFFE ? 100 : nextId + 1;
            var id = nextId;
            if (!RegisterHotKey(source.Handle, id, binding.Modifiers | 0x4000, binding.VirtualKey))
            {
                var nativeError = Marshal.GetLastWin32Error();
                foreach (var added in staged.Keys.Where(x => !registrations.ContainsKey(x)))
                    UnregisterHotKey(source.Handle, added);
                error = $"{action}: hotkey unavailable (Windows error {nativeError}). Previous bindings remain active.";
                return false;
            }
            staged.Add(id, (action, binding));
            nextId = nextId >= 0xBFFE ? 100 : nextId + 1;
        }
        foreach (var removed in registrations.Keys.Where(x => !staged.ContainsKey(x)))
            UnregisterHotKey(source.Handle, removed);
        registrations.Clear();
        foreach (var pair in staged) registrations.Add(pair.Key, pair.Value);
        error = "";
        return true;
    }

    private nint WindowProcedure(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        // Ignore our own mouse and keyboard events if focus changes before delivery.
        if (message is (>= 0x0201 and <= 0x0209) or (>= 0x0100 and <= 0x0107) && NativeClickSink.IsOwnInput)
        { handled = true; return 0; }
        if (message == 0x0312 && registrations.TryGetValue((int)wParam, out var registration))
        {
            // Ignore already queued messages from a previous binding of this ID.
            var key = (uint)((long)lParam >> 16) & 0xFFFF;
            var modifiers = (uint)(long)lParam & 0xFFFF;
            if (key == registration.Binding.VirtualKey && modifiers == registration.Binding.Modifiers)
                callback(registration.Action);
            handled = true;
        }
        return 0;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var id in registrations.Keys) UnregisterHotKey(source.Handle, id);
        registrations.Clear();
        source.RemoveHook(WindowProcedure);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
