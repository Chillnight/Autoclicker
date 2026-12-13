using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using Autoclicker;
using Autoclicker.Core;

internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        if (!ReleaseCheckerTests.Run()) return 1;

        var directory = Path.Combine(Path.GetTempPath(), "autoclicker-ui-tests-" + Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(Path.Combine(directory, "settings.json"));
        var nativeHotkeys = arguments.Contains("--native-hotkeys");
        var initialSettings = new AppSettings();
        if (nativeHotkeys)
        {
            initialSettings = initialSettings with { Hotkeys = new()
            {
                Start = new(6, 0x84), Stop = new(6, 0x85), Trigger = new(6, 0x86), Toggle = new(6, 0x87)
            } };
            store.Save(initialSettings);
        }
        var sink = new RecordingSink();
        var applicationVersion = typeof(MainWindow).Assembly.GetName().Version ?? new Version(1, 0, 0, 0);
        var updateVersion = NextVersion(applicationVersion);
        var updateHandler = new ReleaseResponseHandler(_ => ReleaseResponseHandler.Json(
            $"{{\"tag_name\":\"v{updateVersion}\",\"draft\":false,\"prerelease\":false}}"));
        var updateChecker = new Autoclicker.Services.GitHubReleaseChecker(new HttpClient(updateHandler));
        string? openedRelease = null;
        var app = new Application
        {
            Resources = new ResourceDictionary { Source = new Uri("/Autoclicker;component/Theme.xaml", UriKind.Relative) }
        };
        nint foreground = 1;
        var modifiersHeld = false;
        var modifierReads = 0;
        var window = new MainWindow(store, sink, () => foreground, () =>
        {
            modifierReads++;
            return modifiersHeld;
        }, updateChecker, uri => openedRelease = uri.AbsoluteUri);
        var failures = 0;
        var checks = 0;
        window.Loaded += async (_, _) =>
        {
            try
            {
                await WaitUntilAsync(() => window.IsEnabled);
                window.UpdateLayout();
                Check(window.Icon is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 },
                    "The main window loads the embedded application icon");
                var scroll = (ScrollViewer)window.FindName("MainScrollViewer");
                var apply = Button("ApplyHotkeysButton");
                var applyBottom = apply.TranslatePoint(new Point(0, apply.ActualHeight), scroll).Y;
                Check(scroll.ScrollableHeight < 1 && applyBottom <= scroll.ViewportHeight,
                    "Startup fits the full content and Apply hotkeys without scrolling");
                var updateButton = Button("CheckUpdatesButton");
                var updateStatus = Text("UpdateStatusText");
                var updateButtonBottom = updateButton.TranslatePoint(new Point(0, updateButton.ActualHeight), scroll).Y;
                var updateStatusBottom = updateStatus.TranslatePoint(new Point(0, updateStatus.ActualHeight), scroll).Y;
                Check(updateHandler.RequestCount == 0 && updateButton.IsVisible && updateStatus.IsVisible
                    && updateButtonBottom <= scroll.ViewportHeight && updateStatusBottom <= scroll.ViewportHeight,
                    "Update control and status fit the startup viewport with no startup request");
                updateButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await WaitUntilAsync(() => updateStatus.Text.Contains("is available", StringComparison.Ordinal));
                Check(updateHandler.RequestCount == 1 && Button("OpenReleaseButton").Visibility == Visibility.Visible
                    && openedRelease is null, "New stable release is offered without opening it automatically");
                Button("OpenReleaseButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(openedRelease == $"https://github.com/Chillnight/Autoclicker/releases/tag/v{updateVersion}",
                    "Open release uses the canonical GitHub URL only after a separate click");
                var renderPath = arguments.FirstOrDefault(argument => !argument.StartsWith("--", StringComparison.Ordinal));
                if (renderPath is not null)
                    RenderStartup(window, renderPath);
                Check(Text("StatusText").Text == "Stopped", "Initial stopped status");
                var initialCount = sink.Count;
                Button("TriggerButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(sink.Count == initialCount + 1, "UI trigger produces exactly one click");
                Input("SecondsInput").Text = "0";
                Input("MillisecondsInput").Text = "0";
                Button("StartButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(Text("StatusText").Text == "Stopped" && Text("FeedbackText").Text.Contains("valid interval"), "Zero interval rejected in UI");
                Input("MillisecondsInput").Text = "30";
                var output = (ComboBox)window.FindName("OutputInput");
                output.SelectedIndex = 2;
                Button("StartButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(Text("StatusText").Text == "Active" && !Button("StartButton").IsEnabled, "UI start activates one run");
                openedRelease = null;
                Button("OpenReleaseButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(!Button("CheckUpdatesButton").IsEnabled && openedRelease is null && updateHandler.RequestCount == 1,
                    "Update check and browser handoff are guarded while clicking is active");
                await WaitUntilAsync(() => sink.Count >= initialCount + 3);
                Check(sink.LastButton == ClickButton.Middle, "UI mouse selection reaches engine");
                Button("TriggerButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Button("StopButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var stoppedCount = sink.Count;
                await Task.Delay(100);
                Check(Text("StatusText").Text == "Stopped" && sink.Count == stoppedCount, "UI stop prevents later clicks");
                var randomMode = (CheckBox)window.FindName("RandomIntervalEnabledInput");
                randomMode.IsChecked = true;
                Check(((FrameworkElement)window.FindName("RandomIntervalPanel")).Visibility == Visibility.Visible
                    && ((FrameworkElement)window.FindName("FixedIntervalPanel")).Visibility == Visibility.Collapsed,
                    "Random mode shows editable bounds instead of the fixed interval");
                Input("RandomMinimumInput").Text = "100";
                Input("RandomMaximumInput").Text = "10";
                Button("StartButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(Text("StatusText").Text == "Stopped" && sink.Count == stoppedCount,
                    "UI rejects reversed random bounds");
                Input("RandomMinimumInput").Text = "0";
                Input("RandomMaximumInput").Text = "100";
                Button("StartButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(Text("StatusText").Text == "Stopped" && sink.Count == stoppedCount,
                    "UI rejects a zero random minimum");
                Input("RandomMinimumInput").Text = "10";
                Button("StartButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(Text("StatusText").Text == "Active" && !randomMode.IsEnabled
                    && Text("StatusDetailText").Text.Contains("10–100"), "UI starts the selected random range");
                await WaitUntilAsync(() => sink.Count >= stoppedCount + 2);
                Button("StopButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                stoppedCount = sink.Count;
                await Task.Delay(150);
                Check(Text("StatusText").Text == "Stopped" && sink.Count == stoppedCount,
                    "UI random run stops without later clicks");
                randomMode.IsChecked = false;
                Check(((FrameworkElement)window.FindName("FixedIntervalPanel")).Visibility == Visibility.Visible
                    && Input("MillisecondsInput").Text == "30", "Fixed mode retains its interval after random use");
                if (nativeHotkeys)
                {
                    Check(!Text("FeedbackText").Text.Contains("not activated"), "UI native shortcuts registered");
                    var handle = new WindowInteropHelper(window).Handle;
                    PostMessage(handle, 0x0312, 103, (nint)((0x87 << 16) | 6));
                    await WaitUntilAsync(() => Text("StatusText").Text == "Active");
                    PostMessage(handle, 0x0312, 103, (nint)((0x87 << 16) | 6));
                    await WaitUntilAsync(() => Text("StatusText").Text == "Stopped");
                    Check(true, "UI toggle shortcut starts and stops through WM_HOTKEY");
                    var beforeTrigger = sink.Count;
                    PostMessage(handle, 0x0312, 102, (nint)((0x86 << 16) | 6));
                    await WaitUntilAsync(() => sink.Count == beforeTrigger + 1);
                    Check(true, "UI trigger shortcut dispatches a single click");
                }
                var startField = (TextBox)window.FindName("StartHotkeyInput");
                var stopField = (TextBox)window.FindName("StopHotkeyInput");
                stopField.Tag = startField.Tag;
                Button("ApplyHotkeysButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(Text("FeedbackText").Text.Contains("Duplicate"), "UI duplicate hotkey feedback");
                stopField.Tag = initialSettings.Hotkeys.Stop;
                output.SelectedIndex = 3;
                var keyInput = (ComboBox)window.FindName("KeyboardKeyInput");
                keyInput.SelectedValue = (ushort)0x57;
                var beforeKey = sink.Count;
                Button("TriggerButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(keyInput.IsVisible && sink.Count == beforeKey + 1 && sink.LastTarget == InputTarget.Keyboard(0x57),
                    "UI single press sends selected W exactly once");
                stopField.Tag = new HotkeyBinding(2, 0x57);
                Button("ApplyHotkeysButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(Text("FeedbackText").Text.Contains("selected output key"), "UI rejects Ctrl+W as hotkey while W is output");
                stopField.Tag = initialSettings.Hotkeys.Stop;
                keyInput.SelectedValue = (ushort)initialSettings.Hotkeys.Toggle.VirtualKey;
                beforeKey = sink.Count;
                Button("StartButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Button("TriggerButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(sink.Count == beforeKey && Text("StatusText").Text == "Stopped"
                    && Text("FeedbackText").Text.Contains("already used"), "UI blocks output on an existing hotkey");
                keyInput.SelectedValue = (ushort)0x58;
                randomMode.IsChecked = true;
                Button("StartButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await WaitUntilAsync(() => sink.Count >= beforeKey + 2);
                Button("StopButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var keyboardStoppedCount = sink.Count;
                await Task.Delay(150);
                Check(sink.LastTarget == InputTarget.Keyboard(0x58) && sink.Count == keyboardStoppedCount,
                    "UI random run sends X and stops without later output");
                sink.NextResult = InputResult.NoExternalWindow;
                Button("TriggerButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(sink.Count == keyboardStoppedCount && Text("FeedbackText").Text.Contains("Focus another window"),
                    "UI explains a skipped single key press");
                sink.NextResult = InputResult.Sent;
                if (nativeHotkeys)
                {
                    var handle = new WindowInteropHelper(window).Handle;
                    var beforeModified = sink.Count;
                    modifierReads = 0;
                    modifiersHeld = true;
                    PostMessage(handle, 0x0312, 102, (nint)((0x86 << 16) | 6));
                    await WaitUntilAsync(() => modifierReads > 0);
                    Check(sink.Count == beforeModified, "Modified trigger waits for the modifiers to be released");
                    modifiersHeld = false;
                    await WaitUntilAsync(() => sink.Count == beforeModified + 1);
                    Check(sink.LastTarget == InputTarget.Keyboard(0x58), "Modified trigger sends the selected key after release");

                    beforeModified = sink.Count;
                    modifierReads = 0;
                    modifiersHeld = true;
                    PostMessage(handle, 0x0312, 102, (nint)((0x86 << 16) | 6));
                    await WaitUntilAsync(() => modifierReads > 0);
                    PostMessage(handle, 0x0312, 101, (nint)((0x85 << 16) | 6));
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    modifiersHeld = false;
                    await Task.Delay(60);
                    Check(sink.Count == beforeModified, "Stop cancels a pending modified trigger");

                    modifierReads = 0;
                    modifiersHeld = true;
                    PostMessage(handle, 0x0312, 102, (nint)((0x86 << 16) | 6));
                    await WaitUntilAsync(() => modifierReads > 0);
                    foreground = 2;
                    modifiersHeld = false;
                    await WaitUntilAsync(() => Text("FeedbackText").Text.Contains("canceled"));
                    Check(sink.Count == beforeModified, "Changing focus cancels a pending modified trigger");
                }
                Input("SecondsInput").Text = "1";
                Input("MillisecondsInput").Text = "0";
                Text("FeedbackText").Text = "";
                ((CheckBox)window.FindName("AlwaysOnTopInput")).IsChecked = true;
                randomMode.IsChecked = true;
                window.Close();
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine($"FAIL UI exception: {ex}");
                window.Close();
            }
        };
        app.Run(window);
        if (File.Exists(Path.Combine(directory, "settings.json")))
        {
            var saved = store.Load(out var warning);
            Check(warning == null && saved.MouseButton == ClickButton.Middle && saved.Seconds == 1
                && saved.RandomIntervalEnabled && saved.RandomMinimumMilliseconds == 10
                && saved.RandomMaximumMilliseconds == 100 && saved.OutputMode == OutputMode.Keyboard
                && saved.KeyboardVirtualKey == 0x58 && saved.Hotkeys.Stop == initialSettings.Hotkeys.Stop,
                "UI closing persists settings");
        }
        else Check(false, "UI closing persists settings");
        Console.WriteLine($"UI integration: {checks - failures}/{checks} checks passed.");
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
        return failures == 0 ? 0 : 1;

        static Version NextVersion(Version version) => new(version.Major, version.Minor,
            Math.Max(0, version.Build) + 1, 0);

        TextBlock Text(string name) => window.FindName(name) as TextBlock
            ?? throw new InvalidOperationException($"TextBlock {name} not found.");
        Button Button(string name) => (Button)window.FindName(name);
        TextBox Input(string name) => (TextBox)window.FindName(name);
        void Check(bool condition, string name)
        {
            checks++;
            if (!condition) failures++;
            Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name}");
        }
    }

    private static void RenderStartup(Window window, string outputPath)
    {
        var content = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(content);
        var width = (int)Math.Ceiling(content.ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(content.ActualHeight * dpi.DpiScaleY);
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var path = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var imageFile = File.Create(path);
        encoder.Save(imageFile);
        Console.WriteLine($"Startup content render: {path}");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(5)) throw new TimeoutException("UI state timeout.");
            await Task.Delay(20);
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    private sealed class RecordingSink : IInputSink
    {
        private int count;
        public int Count => Volatile.Read(ref count);
        public InputTarget LastTarget { get; private set; }
        public ClickButton LastButton => LastTarget.MouseButton;
        public InputResult NextResult { get; set; } = InputResult.Sent;

        public InputResult Send(InputTarget target)
        {
            if (NextResult != InputResult.Sent) return NextResult;
            LastTarget = target;
            Interlocked.Increment(ref count);
            return InputResult.Sent;
        }
    }

    private sealed class ReleaseResponseHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int requestCount;
        public int RequestCount => Volatile.Read(ref requestCount);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref requestCount);
            return Task.FromResult(respond(request));
        }

        public static HttpResponseMessage Json(string content) => new(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(content, System.Text.Encoding.UTF8, "application/json")
        };
    }
}
