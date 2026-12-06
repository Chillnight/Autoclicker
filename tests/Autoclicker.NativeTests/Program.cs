using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Autoclicker.Core;
using Autoclicker.Services;

internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        var keyboardResult = TestKeyboardContract();
        if (arguments.Contains("--keyboard-contract") || keyboardResult != 0) return keyboardResult;

        var application = new Application();
        var label = new TextBlock
        {
            Text = "Safe click target\nLeft: 0   Right: 0   Middle: 0",
            FontSize = 26, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
        var target = new Grid { Background = new SolidColorBrush(Color.FromRgb(32, 45, 52)) };
        target.Children.Add(label);
        var window = new Window
        {
            Title = "Autoclicker Native Verification", Width = 680, Height = 320,
            Content = target, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        int left = 0, right = 0, middle = 0, failures = 0, checks = 0, passed = 0;
        target.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left) left++;
            if (e.ChangedButton == MouseButton.Right) right++;
            if (e.ChangedButton == MouseButton.Middle) middle++;
            label.Text = $"Safe click target\nLeft: {left}   Right: {right}   Middle: {middle}";
            e.Handled = true;
        };
        window.Loaded += async (_, _) =>
        {
            try
            {
                using var first = new HwndSource(new HwndSourceParameters("Hotkey test A") { Width = 0, Height = 0 });
                using var second = new HwndSource(new HwndSourceParameters("Hotkey test B") { Width = 0, Height = 0 });
                var actions = new List<HotkeyAction>();
                var binding = new HotkeyBinding(6, 0x86); // Ctrl+Shift+F23
                var empty = new HotkeyBinding(0, 0);
                var settings = new HotkeySettings { Start = binding, Stop = empty, Trigger = empty, Toggle = empty };
                using var service = new HotkeyService(first, actions.Add);
                using var contender = new HotkeyService(second, _ => { });
                var registered = service.TryApply(settings, out var registrationError);
                Check(registered, $"RegisterHotKey succeeds {registrationError}");
                if (!registered) throw new InvalidOperationException("Native desktop hotkey registration unavailable.");
                Check(!contender.TryApply(settings, out _), "Native hotkey conflict detected");
                Check(!service.TryApply(settings with { Stop = binding }, out _), "Duplicate binding rejected");
                var conflict = new HotkeyBinding(6, 0x87);
                var staged = new HotkeyBinding(6, 0x85);
                Check(contender.TryApply(settings with { Start = conflict }, out _), "Conflicting shortcut reserved by second owner");
                Check(!service.TryApply(settings with { Stop = staged, Trigger = conflict }, out _), "Partial shortcut update rolls back on native conflict");
                Check(contender.TryApply(settings with { Start = staged }, out _), "Rollback releases staged registration");
                Check(!contender.TryApply(settings, out _), "Rollback preserves original registration");
                PostMessage(first.Handle, 0x0312, 100, (nint)((binding.VirtualKey << 16) | binding.Modifiers));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Check(actions.SequenceEqual([HotkeyAction.Start]), "WM_HOTKEY dispatch survives failed apply");
                Check(service.TryApply(settings with { Start = empty, Toggle = binding }, out _), "Existing binding reassigned");
                PostMessage(first.Handle, 0x0312, 100, (nint)((binding.VirtualKey << 16) | binding.Modifiers));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Check(actions.Last() == HotkeyAction.Toggle, "Reassigned binding dispatches new action");
                service.Dispose();
                Check(contender.TryApply(settings, out _), "Disposal releases native registration");
            }
            catch (Exception ex) { failures++; Console.WriteLine($"FAIL {ex}"); }
            Console.WriteLine($"Native registration tests: {passed}/{checks} executed checks passed; {11 - checks} checks skipped.");
            if (!arguments.Contains("--interactive")) window.Close();
        };
        application.Run(window);
        return failures == 0 ? 0 : 1;

        void Check(bool condition, string name)
        {
            checks++;
            Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name}");
            if (!condition) failures++; else passed++;
        }
    }

    private static int TestKeyboardContract()
    {
        int checks = 0, passed = 0;
        var calls = new List<NativeClickSink.Input[]>();
        uint Insert(NativeClickSink.Input[] inputs)
        {
            calls.Add(inputs);
            return (uint)inputs.Length;
        }

        Check(NativeClickSink.SendKeyboard(0x57, () => 1, _ => false, Insert) == InputResult.Sent
            && calls.Count == 1 && calls[0].Length == 2
            && IsKey(calls[0][0], 0x57, 0) && IsKey(calls[0][1], 0x57, 2)
            && calls[0][0].Data.Keyboard.ExtraInfo != 0
            && calls[0][0].Data.Keyboard.ExtraInfo == calls[0][1].Data.Keyboard.ExtraInfo,
            "W emits one marked down/up batch");
        calls.Clear();
        Check(NativeClickSink.SendKeyboard(0x25, () => 1, _ => false, Insert) == InputResult.Sent
            && IsKey(calls[0][0], 0x25, 1) && IsKey(calls[0][1], 0x25, 3), "Arrow uses extended-key flags");
        calls.Clear();
        Check(InsertionFails(inputs => { calls.Add(inputs); return 1; }) && calls.Count == 2
            && calls[1].Length == 1 && IsKey(calls[1][0], 0x58, 2), "Partial insertion retries only the release");
        calls.Clear();
        Check(InsertionFails(inputs => { calls.Add(inputs); return 0; }) && calls.Count == 1,
            "Zero insertion does not release another key");
        calls.Clear();
        Check(NativeClickSink.SendKeyboard(0x57, () => 0, _ => false, Insert) == InputResult.NoExternalWindow
            && calls.Count == 0, "No external focus prevents insertion");
        var focusCalls = 0;
        Check(NativeClickSink.SendKeyboard(0x57, () => (nint)(++focusCalls), _ => false, Insert) == InputResult.NoExternalWindow
            && calls.Count == 0, "A foreground change prevents insertion");
        Check(NativeClickSink.SendKeyboard(0x57, () => 1, code => code == 0x11, Insert) == InputResult.ModifierHeld
            && calls.Count == 0, "Held Ctrl prevents an unintended shortcut");
        Check(NativeClickSink.SendKeyboard(0x57, () => 1, code => code == 0x57, Insert) == InputResult.KeyAlreadyDown
            && calls.Count == 0, "A physically held output key is not released");
        Console.WriteLine($"Keyboard native boundary with simulated Win32 calls: {passed}/{checks} checks passed.");
        return passed == checks ? 0 : 1;

        static bool IsKey(NativeClickSink.Input input, ushort key, uint flags) =>
            input.Type == 1 && input.Data.Keyboard.VirtualKey == key && input.Data.Keyboard.Flags == flags;

        static bool InsertionFails(Func<NativeClickSink.Input[], uint> insert)
        {
            try { NativeClickSink.SendKeyboard(0x58, () => 1, _ => false, insert); }
            catch (System.ComponentModel.Win32Exception) { return true; }
            return false;
        }

        void Check(bool success, string label)
        {
            checks++;
            if (success) passed++;
            Console.WriteLine($"{(success ? "PASS" : "FAIL")} {label}");
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
