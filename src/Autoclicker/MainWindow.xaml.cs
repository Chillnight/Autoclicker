using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Autoclicker.Core;
using Autoclicker.Services;

namespace Autoclicker;

public partial class MainWindow : Window
{
    private readonly ClickEngine engine;
    private readonly SettingsStore store;
    private readonly GitHubReleaseChecker releaseChecker;
    private readonly Action<Uri> openRelease;
    private readonly Func<nint> externalForeground;
    private readonly Func<bool> modifiersHeld;
    private readonly SemaphoreSlim saveGate = new(1);
    private AppSettings settings = new();
    private HotkeyService? hotkeys;
    private CancellationTokenSource? pendingSave;
    private CancellationTokenSource? pendingTrigger;
    private CancellationTokenSource? updateCancellation;
    private ClickButton selectedMouseButton;
    private ReleaseCheckResult? availableRelease;
    private bool updateCheckRunning;
    private bool initialized, closing, closeAllowed;

    public MainWindow() : this(new SettingsStore(System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Autoclicker", "settings.json")),
        new NativeClickSink(), NativeClickSink.GetExternalForeground, NativeClickSink.ModifiersHeld,
        new GitHubReleaseChecker(), OpenReleaseInBrowser) { }

    public MainWindow(SettingsStore settingsStore, IInputSink inputSink)
        : this(settingsStore, inputSink, NativeClickSink.GetExternalForeground, NativeClickSink.ModifiersHeld,
            new GitHubReleaseChecker(), OpenReleaseInBrowser) { }

    internal MainWindow(SettingsStore settingsStore, IInputSink inputSink, GitHubReleaseChecker releaseChecker,
        Action<Uri> openRelease)
        : this(settingsStore, inputSink, NativeClickSink.GetExternalForeground, NativeClickSink.ModifiersHeld,
            releaseChecker, openRelease) { }

    internal MainWindow(SettingsStore settingsStore, IInputSink inputSink, Func<nint> externalForeground,
        Func<bool> modifiersHeld, GitHubReleaseChecker releaseChecker, Action<Uri> openRelease)
    {
        store = settingsStore;
        this.releaseChecker = releaseChecker;
        this.openRelease = openRelease;
        engine = new(inputSink);
        this.externalForeground = externalForeground;
        this.modifiersHeld = modifiersHeld;
        InitializeComponent();
        IsEnabled = false;
        KeyboardKeyInput.ItemsSource = KeyboardKeys.Supported.Select(key => new KeyChoice(key, KeyLabel(key))).ToArray();
        engine.Faulted += (_, error) => Dispatcher.BeginInvoke(() =>
        {
            if (closing) return;
            UpdateStatus();
            FeedbackText.Text = $"Clicking stopped: {error.Message}";
        });
        foreach (var input in IntervalFields()) input.LostKeyboardFocus += (_, _) => QueueSave();
        RandomMinimumInput.LostKeyboardFocus += (_, _) => QueueSave();
        RandomMaximumInput.LostKeyboardFocus += (_, _) => QueueSave();
        OutputInput.SelectionChanged += (_, _) => OutputSelectionChanged();
        KeyboardKeyInput.SelectionChanged += (_, _) => OutputSelectionChanged();
        foreach (var input in HotkeyFields())
            input.GotKeyboardFocus += (_, _) => StopClicking();
    }

    internal MainWindow(SettingsStore settingsStore, IInputSink inputSink, Func<nint> externalForeground,
        Func<bool> modifiersHeld)
        : this(settingsStore, inputSink, externalForeground, modifiersHeld, new GitHubReleaseChecker(), OpenReleaseInBrowser) { }

    private IEnumerable<TextBox> IntervalFields() => [HoursInput, MinutesInput, SecondsInput, MillisecondsInput];
    private IEnumerable<TextBox> HotkeyFields() => [StartHotkeyInput, StopHotkeyInput, TriggerHotkeyInput, ToggleHotkeyInput];

    private async void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        LimitStartupHeight(hwnd);
        var dark = 1;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        var result = await Task.Run(() => { var loaded = store.Load(out var warning); return (loaded, warning); });
        if (closing) return;
        settings = result.loaded;
        HoursInput.Text = settings.Hours.ToString("00", CultureInfo.InvariantCulture);
        MinutesInput.Text = settings.Minutes.ToString("00", CultureInfo.InvariantCulture);
        SecondsInput.Text = settings.Seconds.ToString("00", CultureInfo.InvariantCulture);
        MillisecondsInput.Text = settings.Milliseconds.ToString("000", CultureInfo.InvariantCulture);
        RandomMinimumInput.Text = settings.RandomMinimumMilliseconds.ToString(CultureInfo.InvariantCulture);
        RandomMaximumInput.Text = settings.RandomMaximumMilliseconds.ToString(CultureInfo.InvariantCulture);
        RandomIntervalEnabledInput.IsChecked = settings.RandomIntervalEnabled;
        UpdateIntervalMode();
        selectedMouseButton = settings.MouseButton;
        KeyboardKeyInput.SelectedValue = settings.KeyboardVirtualKey;
        OutputInput.SelectedIndex = settings.OutputMode == OutputMode.Keyboard ? 3 : (int)settings.MouseButton;
        UpdateOutputMode();
        AlwaysOnTopInput.IsChecked = settings.AlwaysOnTop;
        Topmost = settings.AlwaysOnTop;
        DisplayHotkeys(settings.Hotkeys);
        hotkeys = new(HwndSource.FromHwnd(hwnd)!, ExecuteHotkey);
        if (!hotkeys.TryApply(settings.Hotkeys, out var error))
            FeedbackText.Text = $"Hotkeys not activated: {error}";
        else if (result.warning != null)
            FeedbackText.Text = $"Default settings loaded. {result.warning}";
        initialized = true;
        UpdateStatus();
        if (SizeToContent == SizeToContent.Height)
        {
            // Fit the startup content, including settings feedback, before restoring manual sizing.
            LimitStartupHeight(hwnd);
            UpdateLayout();
            Height = ActualHeight;
            SizeToContent = SizeToContent.Manual;
        }
        ClearValue(MaxHeightProperty);
        IsEnabled = true;
    }

    private void LimitStartupHeight(nint hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var dpi = GetDpiForWindow(hwnd);
        if (monitor == 0 || dpi == 0 || !GetMonitorInfo(monitor, ref info)) return;

        var workHeight = (info.WorkArea.Bottom - info.WorkArea.Top) * 96d / dpi;
        if (workHeight <= 0) return;

        MinHeight = Math.Min(MinHeight, workHeight);
        MaxHeight = workHeight;
    }

    private void Start_Click(object sender, RoutedEventArgs e) => StartClicking();
    private void Stop_Click(object sender, RoutedEventArgs e) => StopClicking();
    private void Trigger_Click(object sender, RoutedEventArgs e) => TriggerClick();

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (closing || !initialized || engine.IsRunning || updateCheckRunning) return;
        updateCheckRunning = true;
        updateCancellation = new CancellationTokenSource();
        availableRelease = null;
        OpenReleaseButton.Visibility = Visibility.Collapsed;
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Text = "Checking for updates…";
        try
        {
            var current = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0, 0);
            var result = await releaseChecker.CheckAsync(current, updateCancellation.Token);
            if (closing) return;
            switch (result.State)
            {
                case ReleaseCheckState.UpToDate:
                    UpdateStatusText.Text = $"You're up to date (v{result.LatestVersion}).";
                    break;
                case ReleaseCheckState.UpdateAvailable:
                    availableRelease = result;
                    UpdateStatusText.Text = $"Version {result.LatestVersion} is available.";
                    OpenReleaseButton.Visibility = Visibility.Visible;
                    break;
                default:
                    UpdateStatusText.Text = result.Message ?? "Could not check for updates. Try again later.";
                    break;
            }
        }
        catch (OperationCanceledException) when (closing) { }
        finally
        {
            updateCheckRunning = false;
            updateCancellation?.Dispose();
            updateCancellation = null;
            if (!closing) CheckUpdatesButton.IsEnabled = !engine.IsRunning;
        }
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        if (!closing && !engine.IsRunning && availableRelease is { State: ReleaseCheckState.UpdateAvailable, ReleaseUrl: not null } release)
        {
            try { openRelease(release.ReleaseUrl); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
            { UpdateStatusText.Text = "Could not open the release page. Open it from your browser instead."; }
        }
    }

    private static void OpenReleaseInBrowser(Uri uri)
    {
        if (uri.Scheme == Uri.UriSchemeHttps && uri.Host == "github.com"
            && uri.AbsolutePath.StartsWith("/Chillnight/Autoclicker/releases/tag/", StringComparison.Ordinal))
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private bool ReadInterval(out TimeSpan interval)
    {
        if (IntervalInput.TryParse(HoursInput.Text, MinutesInput.Text, SecondsInput.Text,
                MillisecondsInput.Text, out interval, out _)) return true;
        FeedbackText.Text = "Enter a valid interval: hours 0–9999, minutes/seconds 0–59, milliseconds 0–999. Total must be at least 1 ms.";
        return false;
    }

    private bool KeyboardMode => OutputInput.SelectedIndex == 3;

    private InputTarget SelectedOutput => KeyboardMode
        ? InputTarget.Keyboard(KeyboardKeyInput.SelectedValue is ushort key ? key : (ushort)0)
        : InputTarget.Mouse(selectedMouseButton);

    private const string OutputHotkeyConflict = "This output key is already used by an Autoclicker hotkey. Choose another key or change the hotkey.";

    private void OutputSelectionChanged()
    {
        if (OutputInput.SelectedIndex is >= 0 and <= 2)
            selectedMouseButton = (ClickButton)OutputInput.SelectedIndex;
        UpdateOutputMode();
        if (!initialized) return;
        CancelPendingTrigger();
        UpdateStatus();
        if (KeyboardMode && settings.Hotkeys.UsesKey(SelectedOutput.VirtualKey))
            FeedbackText.Text = OutputHotkeyConflict;
        else if (FeedbackText.Text == OutputHotkeyConflict)
            FeedbackText.Text = "";
        QueueSave();
    }

    private void UpdateOutputMode()
    {
        KeyboardPanel.Visibility = KeyboardMode ? Visibility.Visible : Visibility.Collapsed;
        KeyboardColumn.Width = KeyboardMode ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        var singleAction = KeyboardMode ? "Single key press" : "Single click";
        TriggerButton.Content = singleAction;
        TriggerHotkeyLabel.Text = singleAction;
    }

    private bool ReadOutput(out InputTarget target)
    {
        target = SelectedOutput;
        if (!target.IsValid)
        {
            FeedbackText.Text = "Select a supported output key.";
            return false;
        }
        if (target.Mode == OutputMode.Keyboard && settings.Hotkeys.UsesKey(target.VirtualKey))
        {
            FeedbackText.Text = OutputHotkeyConflict;
            return false;
        }
        return true;
    }

    private static string KeyLabel(ushort key) => key switch
    {
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)key).ToString(),
        0x08 => "Backspace",
        0x0D => "Enter",
        0x21 => "Page Up",
        0x22 => "Page Down",
        _ => KeyInterop.KeyFromVirtualKey(key).ToString()
    };

    private sealed record KeyChoice(ushort VirtualKey, string Label)
    {
        public override string ToString() => Label;
    }

    private bool ReadRandomInterval(out TimeSpan minimum, out TimeSpan maximum)
    {
        if (RandomIntervalInput.TryParse(RandomMinimumInput.Text, RandomMaximumInput.Text,
                out minimum, out maximum, out var error)) return true;
        FeedbackText.Text = error;
        return false;
    }

    private void RandomInterval_Changed(object sender, RoutedEventArgs e)
    {
        if (FixedIntervalPanel is null || RandomIntervalPanel is null) return;
        UpdateIntervalMode();
        QueueSave();
    }

    private void UpdateIntervalMode()
    {
        var random = RandomIntervalEnabledInput.IsChecked == true;
        FixedIntervalPanel.Visibility = random ? Visibility.Collapsed : Visibility.Visible;
        RandomIntervalPanel.Visibility = random ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartClicking()
    {
        if (!initialized || closing || engine.IsRunning || !ReadOutput(out var target)) return;
        CancelPendingTrigger();
        try
        {
            bool started;
            if (RandomIntervalEnabledInput.IsChecked == true)
            {
                if (!ReadRandomInterval(out var minimum, out var maximum)) return;
                started = engine.StartRandom(minimum, maximum, target);
            }
            else
            {
                if (!ReadInterval(out var interval)) return;
                started = engine.Start(interval, target);
            }
            if (!started) return;
            FeedbackText.Text = "Active – use Stop or the global shortcut to stop.";
            QueueSave();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        { FeedbackText.Text = $"Could not start: {ex.Message}"; }
        UpdateStatus();
    }

    private void StopClicking()
    {
        CancelPendingTrigger();
        engine.Stop();
        UpdateStatus();
    }

    private void CancelPendingTrigger() => pendingTrigger?.Cancel();

    private void TriggerClick()
    {
        if (!initialized || closing || !ReadOutput(out var target)) return;
        CancelPendingTrigger();
        SendSingleOutput(target);
    }

    private void SendSingleOutput(InputTarget target)
    {
        try
        {
            FeedbackText.Text = engine.Trigger(target) switch
            {
                InputResult.NoExternalWindow => "Focus another window and use the single-press hotkey.",
                InputResult.KeyAlreadyDown => "Release the selected key before sending it again.",
                InputResult.ModifierHeld => "Release Ctrl, Alt, Shift and the Windows key before sending the key.",
                _ => target.Mode == OutputMode.Keyboard ? "Single key press sent." : "Single click sent."
            };
        }
        catch (Win32Exception ex) { FeedbackText.Text = $"Input failed: {ex.Message}"; }
    }

    private async void TriggerWithModifiers()
    {
        if (!ReadOutput(out var target)) return;
        CancelPendingTrigger();
        var foreground = externalForeground();
        if (foreground == 0)
        {
            FeedbackText.Text = "Focus another window and use the single-press hotkey.";
            return;
        }

        using var cancellation = new CancellationTokenSource();
        pendingTrigger = cancellation;
        var startTimestamp = Stopwatch.GetTimestamp();
        var timeout = TimeSpan.FromMilliseconds(400);
        try
        {
            while (modifiersHeld() && externalForeground() == foreground && Stopwatch.GetElapsedTime(startTimestamp) < timeout)
            {
                await Task.Delay(20, cancellation.Token);
            }
            if (cancellation.IsCancellationRequested) return;
            if (externalForeground() == foreground && Stopwatch.GetElapsedTime(startTimestamp) < timeout)
                SendSingleOutput(target);
            else FeedbackText.Text = "Single key press canceled. Keep the target focused and release the hotkey promptly.";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(pendingTrigger, cancellation)) pendingTrigger = null;
        }
    }

    private void ExecuteHotkey(HotkeyAction action)
    {
        if (closing || !initialized) return;
        if (IsActive && Keyboard.FocusedElement is TextBox field && HotkeyFields().Contains(field))
        {
            var binding = settings.Hotkeys.Entries().First(x => x.Action == action).Binding;
            field.Tag = binding;
            field.Text = FormatHotkey(binding);
            FeedbackText.Text = "Shortcut captured. Select Apply hotkeys to activate it.";
            return;
        }
        switch (action)
        {
            case HotkeyAction.Start: StartClicking(); break;
            case HotkeyAction.Stop: StopClicking(); break;
            case HotkeyAction.Trigger:
                if (KeyboardMode && settings.Hotkeys.Trigger.Modifiers != 0) TriggerWithModifiers();
                else TriggerClick();
                break;
            case HotkeyAction.Toggle:
                if (engine.IsRunning) StopClicking(); else StartClicking();
                break;
        }
    }

    private void Hotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab) return;
        e.Handled = true;
        var field = (TextBox)sender;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var binding = key is Key.Back or Key.Delete && modifiers == ModifierKeys.None
            ? new HotkeyBinding(0, 0)
            : new HotkeyBinding((uint)modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
        if (!binding.IsValid)
        {
            FeedbackText.Text = "Use F1–F24 (except F12), or combine a key with Ctrl, Alt, or Shift. Windows shortcuts are reserved.";
            return;
        }
        field.Tag = binding;
        field.Text = FormatHotkey(binding);
        FeedbackText.Text = "Shortcut captured. Select Apply hotkeys to activate it.";
    }

    private void ApplyHotkeys_Click(object sender, RoutedEventArgs e)
    {
        StopClicking();
        var candidate = new HotkeySettings
        {
            Start = (HotkeyBinding)StartHotkeyInput.Tag,
            Stop = (HotkeyBinding)StopHotkeyInput.Tag,
            Trigger = (HotkeyBinding)TriggerHotkeyInput.Tag,
            Toggle = (HotkeyBinding)ToggleHotkeyInput.Tag
        };
        if (!candidate.IsValid)
        { FeedbackText.Text = "Duplicate or invalid hotkeys. Previous bindings remain active."; return; }
        if (KeyboardMode && candidate.UsesKey(SelectedOutput.VirtualKey))
        { FeedbackText.Text = "A hotkey uses the selected output key. Previous bindings remain active."; return; }
        var error = "Hotkey service is not ready.";
        if (hotkeys == null || !hotkeys.TryApply(candidate, out error))
        { FeedbackText.Text = $"Hotkey unavailable: {error}"; return; }
        settings = settings with { Hotkeys = candidate };
        CaptureSettings();
        FeedbackText.Text = "Hotkeys activated.";
        QueueSave();
        Keyboard.ClearFocus();
    }

    private void DisplayHotkeys(HotkeySettings configuration)
    {
        foreach (var (field, entry) in HotkeyFields().Zip(configuration.Entries()))
        { field.Tag = entry.Binding; field.Text = FormatHotkey(entry.Binding); }
    }

    private static string FormatHotkey(HotkeyBinding binding)
    {
        if (binding.IsEmpty) return "Not assigned";
        var parts = new List<string>();
        if ((binding.Modifiers & 2) != 0) parts.Add("Ctrl");
        if ((binding.Modifiers & 1) != 0) parts.Add("Alt");
        if ((binding.Modifiers & 4) != 0) parts.Add("Shift");
        parts.Add(KeyInterop.KeyFromVirtualKey((int)binding.VirtualKey).ToString());
        return string.Join(" + ", parts);
    }

    private void AlwaysOnTop_Changed(object sender, RoutedEventArgs e)
    { Topmost = AlwaysOnTopInput.IsChecked == true; QueueSave(); }

    private void UpdateStatus()
    {
        var running = engine.IsRunning;
        StatusText.Text = running ? "Active" : "Stopped";
        StatusDetailText.Text = running
            ? RandomIntervalEnabledInput.IsChecked == true
                ? $"Random delay: {RandomMinimumInput.Text}–{RandomMaximumInput.Text} ms"
                : KeyboardMode ? $"Repeating {KeyLabel(SelectedOutput.VirtualKey)} in the focused window" : "Clicking at the current cursor position"
            : KeyboardMode ? "Focus the target window, then use a hotkey." : "Ready when you are";
        StatusIndicator.Fill = new SolidColorBrush(running ? Color.FromRgb(86, 214, 183) : Color.FromRgb(127, 140, 151));
        StartButton.IsEnabled = !running;
        StopButton.IsEnabled = running;
        ClickSettingsPanel.IsEnabled = !running;
        CheckUpdatesButton.IsEnabled = !running && !updateCheckRunning;
        OpenReleaseButton.IsEnabled = !running;
    }

    private AppSettings CaptureSettings()
    {
        // Preserve the last valid value of an inactive or temporarily invalid field.
        if (IntervalInput.TryParse(HoursInput.Text, MinutesInput.Text, SecondsInput.Text, MillisecondsInput.Text,
                out var interval, out _))
            settings = settings with { Hours = (int)interval.TotalHours, Minutes = interval.Minutes,
                Seconds = interval.Seconds, Milliseconds = interval.Milliseconds };
        if (RandomIntervalInput.TryParse(RandomMinimumInput.Text, RandomMaximumInput.Text,
                out var minimum, out var maximum, out _))
            settings = settings with { RandomMinimumMilliseconds = minimum.Ticks / TimeSpan.TicksPerMillisecond,
                RandomMaximumMilliseconds = maximum.Ticks / TimeSpan.TicksPerMillisecond };
        settings = settings with { RandomIntervalEnabled = RandomIntervalEnabledInput.IsChecked == true };
        var target = SelectedOutput;
        var key = KeyboardKeyInput.SelectedValue is ushort selectedKey ? selectedKey : settings.KeyboardVirtualKey;
        if (target.IsValid && (!KeyboardMode || !settings.Hotkeys.UsesKey(key)))
            settings = settings with { OutputMode = target.Mode, KeyboardVirtualKey = key };
        return settings = settings with { MouseButton = selectedMouseButton, AlwaysOnTop = Topmost };
    }

    private async void QueueSave()
    {
        if (!initialized || closing) return;
        pendingSave?.Cancel();
        var cancellation = new CancellationTokenSource();
        pendingSave = cancellation;
        try
        {
            await Task.Delay(350, cancellation.Token);
            var snapshot = CaptureSettings();
            await PersistAsync(snapshot);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(pendingSave, cancellation)) pendingSave = null;
            cancellation.Dispose();
        }
    }

    private async Task PersistAsync(AppSettings snapshot)
    {
        await saveGate.WaitAsync();
        try { await Task.Run(() => store.Save(snapshot)); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        { FeedbackText.Text = $"Could not save settings: {ex.Message}"; }
        finally { saveGate.Release(); }
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (closeAllowed) return;
        e.Cancel = true;
        if (closing) return;
        closing = true;
        updateCancellation?.Cancel();
        CancelPendingTrigger();
        engine.Dispose();
        hotkeys?.Dispose();
        releaseChecker.Dispose();
        pendingSave?.Cancel();
        IsEnabled = false;
        if (initialized) await PersistAsync(CaptureSettings());
        closeAllowed = true;
        Close();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }
}
