using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Autoclicker.Core;

var tests = new (string Name, Func<Task> Run)[]
{
    ("interval parsing boundaries", TestIntervalParsingAsync),
    ("random interval parsing and sampling", TestRandomIntervalInputAsync),
    ("first click timing and duplicate start", TestFirstClickAndDuplicateStartAsync),
    ("one millisecond interval and stop", TestOneMillisecondIntervalAsync),
    ("random run clicks and stops", TestRandomRunAsync),
    ("long random wait cancels", TestLongRandomWaitAsync),
    ("fixed and random starts prevent duplicates", TestFixedAndRandomDuplicatesAsync),
    ("stop cancels a long delay", TestStopCancelsLongDelayAsync),
    ("stop waits for in-flight injection", TestStopWaitsForInjectionAsync),
    ("concurrent stop and start", TestConcurrentStopStartAsync),
    ("trigger works while idle and running", TestTriggerAsync),
    ("loop faults are reported and stop the engine", TestLoopFaultAsync),
    ("trigger faults are synchronous", TestTriggerFaultAsync),
    ("disposal is idempotent", TestDisposalAsync),
    ("settings store roundtrip and validation", TestSettingsStoreAsync),
    ("legacy settings retain interval and button", TestLegacySettingsAsync),
    ("malformed settings use a backup and defaults", TestMalformedSettingsAsync),
    ("hotkey validation rejects duplicates", TestHotkeyValidationAsync),
    ("keyboard targets are supported and engine paths are preserved", TestKeyboardTargetsAsync),
    ("keyboard settings validate keys and hotkey collisions", TestKeyboardSettingsValidationAsync),
    ("skipped automatic output is not an engine fault", TestSkippedOutputAsync)
};

var failures = new List<string>();
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception exception)
    {
        failures.Add($"FAIL {test.Name}: {exception}");
        Console.WriteLine(failures[^1]);
    }
}

Console.WriteLine($"{tests.Length - failures.Count}/{tests.Length} tests passed.");
return failures.Count == 0 ? 0 : 1;

static Task TestIntervalParsingAsync()
{
    Assert.True(IntervalInput.TryParse("0", "0", "0", "1", out var minimum, out var error), error);
    Assert.Equal(TimeSpan.FromMilliseconds(1), minimum);

    Assert.True(IntervalInput.TryParse("9999", "59", "59", "999", out var maximum, out error), error);
    Assert.Equal(TimeSpan.FromHours(9999).Add(TimeSpan.FromMinutes(59)).Add(TimeSpan.FromSeconds(59)).Add(TimeSpan.FromMilliseconds(999)), maximum);

    Assert.False(IntervalInput.TryParse("0", "0", "0", "0", out _, out error));
    Assert.True(error.Contains("greater than zero", StringComparison.Ordinal));
    Assert.False(IntervalInput.TryParse("10000", "0", "0", "0", out _, out error));
    Assert.True(error.Contains("Hours", StringComparison.Ordinal));
    Assert.False(IntervalInput.TryParse("0", "60", "0", "0", out _, out error));
    Assert.True(error.Contains("Minutes", StringComparison.Ordinal));
    Assert.False(IntervalInput.TryParse("0", "0", "60", "0", out _, out error));
    Assert.True(error.Contains("Seconds", StringComparison.Ordinal));
    Assert.False(IntervalInput.TryParse("0", "0", "0", "1000", out _, out error));
    Assert.True(error.Contains("Milliseconds", StringComparison.Ordinal));
    Assert.False(IntervalInput.TryParse("one", "0", "0", "0", out _, out error));
    Assert.NotEmpty(error);

    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);
    Assert.False(engine.Start(TimeSpan.Zero, ClickButton.Left));
    Assert.True(engine.Start(maximum, ClickButton.Left));
    engine.Stop();
    Assert.False(engine.Start(maximum.Add(TimeSpan.FromMilliseconds(1)), ClickButton.Left));
    return Task.CompletedTask;
}

static Task TestRandomIntervalInputAsync()
{
    Assert.True(RandomIntervalInput.TryParse("1", "1", out var minimum, out var maximum, out var error), error);
    Assert.Equal(TimeSpan.FromMilliseconds(1), minimum);
    Assert.Equal(minimum, maximum);

    Assert.True(RandomIntervalInput.TryParse(
        RandomIntervalInput.MaximumMilliseconds.ToString(CultureInfo.InvariantCulture),
        RandomIntervalInput.MaximumMilliseconds.ToString(CultureInfo.InvariantCulture),
        out minimum,
        out maximum,
        out error), error);
    var maximumInterval = TimeSpan.FromTicks(RandomIntervalInput.MaximumMilliseconds * TimeSpan.TicksPerMillisecond);
    Assert.Equal(maximumInterval, minimum);
    Assert.Equal(maximumInterval, maximum);

    Assert.False(RandomIntervalInput.TryParse("0", "10", out _, out _, out error));
    Assert.NotEmpty(error);
    Assert.False(RandomIntervalInput.TryParse("11", "10", out _, out _, out error));
    Assert.True(error.Contains("must not exceed", StringComparison.Ordinal));
    Assert.False(RandomIntervalInput.TryParse("1", "36000000000", out _, out _, out error));
    Assert.NotEmpty(error);
    Assert.False(RandomIntervalInput.TryParse("not-a-number", "10", out _, out _, out error));
    Assert.NotEmpty(error);

    Assert.True(RandomIntervalInput.IsValid(1, 1));
    Assert.True(RandomIntervalInput.IsValid(RandomIntervalInput.MaximumMilliseconds, RandomIntervalInput.MaximumMilliseconds));
    Assert.False(RandomIntervalInput.IsValid(0, 10));
    Assert.False(RandomIntervalInput.IsValid(11, 10));
    Assert.False(RandomIntervalInput.IsValid(1, RandomIntervalInput.MaximumMilliseconds + 1));

    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);
    Assert.True(engine.StartRandom(maximumInterval, maximumInterval, ClickButton.Left));
    engine.Stop();
    Assert.False(engine.StartRandom(
        maximumInterval.Add(TimeSpan.FromMilliseconds(1)),
        maximumInterval.Add(TimeSpan.FromMilliseconds(1)),
        ClickButton.Left));

    var samples = Enumerable.Range(0, 200)
        .Select(_ => RandomIntervalInput.SampleMilliseconds(1, 1000))
        .ToArray();
    Assert.True(samples.All(sample => sample is >= 1 and <= 1000));
    Assert.True(samples.Distinct().Count() > 1, "Random samples did not vary across a wide range.");
    Assert.True(Enumerable.Range(0, 20).All(_ => RandomIntervalInput.SampleMilliseconds(73, 73) == 73));
    return Task.CompletedTask;
}

static async Task TestFirstClickAndDuplicateStartAsync()
{
    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);
    var interval = TimeSpan.FromMilliseconds(250);
    var startTimestamp = Stopwatch.GetTimestamp();

    Assert.True(engine.Start(interval, ClickButton.Left));
    Assert.False(engine.Start(TimeSpan.FromMilliseconds(20), ClickButton.Right));
    Assert.True(engine.IsRunning);

    await sink.WaitForCountAsync(1, TimeSpan.FromSeconds(3));
    Assert.True(Stopwatch.GetElapsedTime(startTimestamp) >= interval, "The first automatic click occurred before the interval elapsed.");
    await Task.Delay(100);
    Assert.Equal(1, sink.Count);
    engine.Stop();
}

static async Task TestStopCancelsLongDelayAsync()
{
    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);
    Assert.True(engine.Start(TimeSpan.FromHours(1), ClickButton.Left));
    engine.Stop();
    engine.Stop();
    Assert.False(engine.IsRunning);

    await Task.Delay(80);
    Assert.Equal(0, sink.Count);
}

static async Task TestOneMillisecondIntervalAsync()
{
    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);
    Assert.True(engine.Start(TimeSpan.FromMilliseconds(1), ClickButton.Left));

    await sink.WaitForCountAsync(2, TimeSpan.FromSeconds(3));
    engine.Stop();
    var clicksAfterStop = sink.Count;
    await Task.Delay(80);
    Assert.Equal(clicksAfterStop, sink.Count);
}

static async Task TestRandomRunAsync()
{
    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);
    Assert.True(engine.StartRandom(TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(20), ClickButton.Middle));

    await sink.WaitForCountAsync(3, TimeSpan.FromSeconds(3));
    engine.Stop();
    var clicksAfterStop = sink.Count;
    await Task.Delay(80);
    Assert.Equal(clicksAfterStop, sink.Count);
    Assert.True(sink.Buttons.All(button => button == ClickButton.Middle));
}

static async Task TestLongRandomWaitAsync()
{
    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);
    Assert.True(engine.StartRandom(TimeSpan.FromHours(1), TimeSpan.FromHours(2), ClickButton.Left));
    engine.Stop();
    Assert.False(engine.IsRunning);

    await Task.Delay(80);
    Assert.Equal(0, sink.Count);
}

static Task TestFixedAndRandomDuplicatesAsync()
{
    var sink = new RecordingSink();
    var engine = new ClickEngine(sink);
    Assert.False(engine.StartRandom(TimeSpan.Zero, TimeSpan.FromMilliseconds(1), ClickButton.Left));
    Assert.False(engine.StartRandom(TimeSpan.FromMilliseconds(2), TimeSpan.FromMilliseconds(1), ClickButton.Left));
    Assert.False(engine.StartRandom(TimeSpan.FromTicks(TimeSpan.TicksPerMillisecond + 1), TimeSpan.FromMilliseconds(2), ClickButton.Left));

    Assert.True(engine.Start(TimeSpan.FromHours(1), ClickButton.Left));
    Assert.False(engine.StartRandom(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20), ClickButton.Right));
    engine.Stop();

    Assert.True(engine.StartRandom(TimeSpan.FromHours(1), TimeSpan.FromHours(2), ClickButton.Right));
    Assert.False(engine.Start(TimeSpan.FromMilliseconds(10), ClickButton.Left));
    Assert.False(engine.StartRandom(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), ClickButton.Middle));
    engine.Stop();

    engine.Dispose();
    Assert.False(engine.StartRandom(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), ClickButton.Left));
    return Task.CompletedTask;
}

static async Task TestStopWaitsForInjectionAsync()
{
    var sink = new BlockingSink();
    using var engine = new ClickEngine(sink);
    Assert.True(engine.Start(TimeSpan.FromMilliseconds(20), ClickButton.Left));

    await sink.Entered.WaitAsync(TimeSpan.FromSeconds(3));
    var stopTask = Task.Run(engine.Stop);
    try
    {
        await Task.Delay(50);
        Assert.False(stopTask.IsCompleted, "Stop returned while an injection was still in progress.");
    }
    finally
    {
        sink.Release();
    }

    await stopTask.WaitAsync(TimeSpan.FromSeconds(3));
    var clicksAtStop = sink.Count;
    await Task.Delay(80);
    Assert.Equal(clicksAtStop, sink.Count);
}

static async Task TestConcurrentStopStartAsync()
{
    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);

    for (var iteration = 0; iteration < 30; iteration++)
    {
        if (!engine.IsRunning)
        {
            Assert.True(engine.Start(TimeSpan.FromMilliseconds(3), ClickButton.Left));
        }

        await sink.WaitForCountAsync(sink.Count + 1, TimeSpan.FromSeconds(1));

        using var barrier = new Barrier(3);
        var start = Task.Run(() =>
        {
            barrier.SignalAndWait();
            engine.Start(TimeSpan.FromMilliseconds(3), ClickButton.Left);
        });
        var stop = Task.Run(() =>
        {
            barrier.SignalAndWait();
            engine.Stop();
        });
        barrier.SignalAndWait();
        await Task.WhenAll(start, stop);
    }

    engine.Stop();
    var clicksAfterStop = sink.Count;
    await Task.Delay(80);
    Assert.Equal(clicksAfterStop, sink.Count);
    Assert.Equal(1, sink.MaximumConcurrentClicks);
}

static Task TestTriggerAsync()
{
    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);

    engine.Trigger(ClickButton.Middle);
    Assert.SequenceEqual(new[] { ClickButton.Middle }, sink.Buttons);

    Assert.True(engine.Start(TimeSpan.FromHours(1), ClickButton.Left));
    engine.Trigger(ClickButton.Right);
    Assert.SequenceEqual(new[] { ClickButton.Middle, ClickButton.Right }, sink.Buttons);
    engine.Stop();
    return Task.CompletedTask;
}

static async Task TestKeyboardTargetsAsync()
{
    var sink = new RecordingSink();
    using var engine = new ClickEngine(sink);
    var w = InputTarget.Keyboard(0x57);
    var x = InputTarget.Keyboard(0x58);

    Assert.True(w.IsValid);
    Assert.Equal(InputResult.Sent, engine.Trigger(w));
    Assert.SequenceEqual(new[] { w }, sink.Targets);

    Assert.True(engine.Start(TimeSpan.FromMilliseconds(20), w));
    await sink.WaitForCountAsync(2, TimeSpan.FromSeconds(3));
    engine.Stop();
    var fixedCountAfterStop = sink.Count;
    await Task.Delay(80);
    Assert.Equal(fixedCountAfterStop, sink.Count);
    Assert.True(sink.Targets.Take(fixedCountAfterStop).All(target => target == w));

    Assert.True(engine.StartRandom(TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(12), x));
    await sink.WaitForCountAsync(fixedCountAfterStop + 2, TimeSpan.FromSeconds(3));
    engine.Stop();
    var randomCountAfterStop = sink.Count;
    await Task.Delay(80);
    Assert.Equal(randomCountAfterStop, sink.Count);
    Assert.True(sink.Targets.Skip(fixedCountAfterStop).All(target => target == x));

    Assert.False(engine.Start(TimeSpan.FromMilliseconds(10), InputTarget.Keyboard(0x11)));
    Assert.False(engine.StartRandom(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), default(InputTarget)));
    Assert.Throws<ArgumentOutOfRangeException>(() => engine.Trigger(InputTarget.Keyboard(0x11)));
    Assert.True(KeyboardKeys.Supported.Contains((ushort)0x41));
    Assert.True(KeyboardKeys.Supported.Contains((ushort)0x30));
    Assert.True(KeyboardKeys.Supported.Contains((ushort)0x25));
    Assert.True(KeyboardKeys.Supported.Contains((ushort)0x87));
    Assert.False(KeyboardKeys.IsSupported(0x11));
    Assert.False(KeyboardKeys.IsSupported(0x7B));
}

static Task TestKeyboardSettingsValidationAsync()
{
    var defaultSettings = new AppSettings();
    Assert.Equal(OutputMode.Mouse, defaultSettings.OutputMode);
    Assert.Equal((ushort)0x57, defaultSettings.KeyboardVirtualKey);
    Assert.True(defaultSettings.IsValid);

    var keyboardSettings = defaultSettings with { OutputMode = OutputMode.Keyboard };
    Assert.True(keyboardSettings.IsValid);
    Assert.False(keyboardSettings with { KeyboardVirtualKey = 0x11 } is { IsValid: true });
    Assert.False(keyboardSettings with { KeyboardVirtualKey = 0x76 } is { IsValid: true });
    Assert.False(keyboardSettings with
    {
        KeyboardVirtualKey = 0x57,
        Hotkeys = defaultSettings.Hotkeys with { Start = new(2, 0x57) }
    } is { IsValid: true });

    var ctrlWMouse = defaultSettings with
    {
        Hotkeys = defaultSettings.Hotkeys with { Start = new(2, 0x57) }
    };
    Assert.True(ctrlWMouse.IsValid);
    Assert.True(ctrlWMouse.Hotkeys.UsesKey(0x57));
    return Task.CompletedTask;
}

static async Task TestSkippedOutputAsync()
{
    var sink = new RecordingSink(result: _ => InputResult.NoExternalWindow);
    using var engine = new ClickEngine(sink);
    var faults = 0;
    engine.Faulted += (_, _) => faults++;

    Assert.True(engine.Start(TimeSpan.FromMilliseconds(5), InputTarget.Keyboard(0x57)));
    await sink.WaitForCountAsync(2, TimeSpan.FromSeconds(3));
    engine.Stop();
    Assert.Equal(0, faults);
    Assert.Equal(InputResult.NoExternalWindow, engine.Trigger(InputTarget.Keyboard(0x57)));
}

static async Task TestLoopFaultAsync()
{
    var expected = new InvalidOperationException("test sink failure");
    var sink = new RecordingSink(_ => throw expected);
    using var engine = new ClickEngine(sink);
    var fault = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
    engine.Faulted += (_, exception) => fault.TrySetResult(exception);

    Assert.True(engine.Start(TimeSpan.FromMilliseconds(20), ClickButton.Left));
    var actual = await fault.Task.WaitAsync(TimeSpan.FromSeconds(3));
    Assert.Same(expected, actual);
    await TestWait.WaitUntilAsync(() => !engine.IsRunning, TimeSpan.FromSeconds(1));
}

static Task TestTriggerFaultAsync()
{
    var expected = new InvalidOperationException("trigger failure");
    var sink = new RecordingSink(_ => throw expected);
    using var engine = new ClickEngine(sink);
    var faultEvents = 0;
    engine.Faulted += (_, _) => faultEvents++;

    var actual = Assert.Throws<InvalidOperationException>(() => engine.Trigger(ClickButton.Left));
    Assert.Same(expected, actual);
    Assert.Equal(0, faultEvents);
    return Task.CompletedTask;
}

static Task TestDisposalAsync()
{
    var sink = new RecordingSink();
    var engine = new ClickEngine(sink);
    Assert.True(engine.Start(TimeSpan.FromHours(1), ClickButton.Left));
    engine.Dispose();
    engine.Dispose();
    engine.Stop();

    Assert.False(engine.IsRunning);
    Assert.False(engine.Start(TimeSpan.FromMilliseconds(1), ClickButton.Left));
    Assert.Throws<ObjectDisposedException>(() => engine.Trigger(ClickButton.Left));
    Assert.Equal(0, sink.Count);
    return Task.CompletedTask;
}

static Task TestSettingsStoreAsync()
{
    using var directory = new TemporaryDirectory();
    var path = Path.Combine(directory.Path, "settings.json");
    var store = new SettingsStore(path);
    var settings = new AppSettings
    {
        Hours = 2,
        Minutes = 3,
        Seconds = 4,
        Milliseconds = 5,
        RandomIntervalEnabled = true,
        RandomMinimumMilliseconds = 25,
        RandomMaximumMilliseconds = 250,
        MouseButton = ClickButton.Middle,
        AlwaysOnTop = true,
        Hotkeys = new HotkeySettings
        {
            Start = new(0, 0x76),
            Stop = new(0, 0x77),
            Trigger = new(0, 0x78),
            Toggle = new(0, 0x75)
        }
    };

    store.Save(settings);
    var loaded = store.Load(out var warning);
    Assert.Null(warning);
    Assert.Equal(settings, loaded);

    Assert.Throws<ArgumentException>(() => store.Save(settings with { Minutes = 60 }));
    Assert.Throws<ArgumentException>(() => store.Save(settings with { RandomMinimumMilliseconds = 251 }));
    Assert.Throws<ArgumentException>(() => store.Save(settings with { RandomMaximumMilliseconds = RandomIntervalInput.MaximumMilliseconds + 1 }));
    return Task.CompletedTask;
}

static Task TestLegacySettingsAsync()
{
    using var directory = new TemporaryDirectory();
    var path = Path.Combine(directory.Path, "settings.json");
    File.WriteAllText(path, """
        {
          "Hours": 2,
          "Minutes": 3,
          "Seconds": 4,
          "Milliseconds": 5,
          "MouseButton": "Right",
          "Hotkeys": { "Start": { "Modifiers": 2, "VirtualKey": 87 } },
          "AlwaysOnTop": true,
          "Theme": "Dark"
        }
        """);

    var loaded = new SettingsStore(path).Load(out var warning);
    Assert.Null(warning);
    Assert.True(loaded.IsValid);
    Assert.Equal(2, loaded.Hours);
    Assert.Equal(3, loaded.Minutes);
    Assert.Equal(4, loaded.Seconds);
    Assert.Equal(5, loaded.Milliseconds);
    Assert.Equal(ClickButton.Right, loaded.MouseButton);
    Assert.Equal(OutputMode.Mouse, loaded.OutputMode);
    Assert.Equal((ushort)0x57, loaded.KeyboardVirtualKey);
    Assert.True(loaded.Hotkeys.UsesKey(0x57));
    Assert.True(loaded.AlwaysOnTop);
    Assert.False(loaded.RandomIntervalEnabled);
    Assert.Equal(10L, loaded.RandomMinimumMilliseconds);
    Assert.Equal(100L, loaded.RandomMaximumMilliseconds);
    return Task.CompletedTask;
}

static Task TestMalformedSettingsAsync()
{
    using var directory = new TemporaryDirectory();
    var path = Path.Combine(directory.Path, "settings.json");
    File.WriteAllText(path, "{ malformed json");
    var loaded = new SettingsStore(path).Load(out var warning);

    Assert.NotEmpty(warning);
    Assert.True(loaded.IsValid);
    Assert.Equal(1, Directory.GetFiles(directory.Path, "settings.json.invalid-*").Length);
    Assert.Equal("{ malformed json", File.ReadAllText(Directory.GetFiles(directory.Path, "settings.json.invalid-*")[0]));
    return Task.CompletedTask;
}

static Task TestHotkeyValidationAsync()
{
    var valid = new HotkeySettings();
    Assert.True(valid.IsValid);
    Assert.True(valid with { Trigger = new(0, 0) } is { IsValid: true });
    Assert.False(valid with { Stop = valid.Start } is { IsValid: true });
    Assert.True(valid with { Start = new(0, 0) } is { IsValid: true });
    Assert.False(valid with { Start = new(8, 0x76) } is { IsValid: true });
    return Task.CompletedTask;
}

sealed class RecordingSink(Action<InputTarget>? beforeRecord = null, Func<InputTarget, InputResult>? result = null) : IInputSink
{
    private readonly ConcurrentQueue<InputTarget> _targets = new();
    private int _concurrentClicks;
    private int _maximumConcurrentClicks;

    public int Count => _targets.Count;
    public InputTarget[] Targets => _targets.ToArray();
    public ClickButton[] Buttons => _targets.Select(target => target.MouseButton).ToArray();
    public int MaximumConcurrentClicks => Volatile.Read(ref _maximumConcurrentClicks);

    public InputResult Send(InputTarget target)
    {
        var concurrent = Interlocked.Increment(ref _concurrentClicks);
        UpdateMaximum(concurrent);
        try
        {
            beforeRecord?.Invoke(target);
            _targets.Enqueue(target);
            return result?.Invoke(target) ?? InputResult.Sent;
        }
        finally
        {
            Interlocked.Decrement(ref _concurrentClicks);
        }
    }

    public async Task WaitForCountAsync(int count, TimeSpan timeout)
    {
        await TestWait.WaitUntilAsync(() => Count >= count, timeout);
    }

    private void UpdateMaximum(int value)
    {
        while (true)
        {
            var current = Volatile.Read(ref _maximumConcurrentClicks);
            if (current >= value || Interlocked.CompareExchange(ref _maximumConcurrentClicks, value, current) == current)
            {
                return;
            }
        }
    }
}

sealed class BlockingSink : IInputSink
{
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ManualResetEventSlim _release = new();
    private int _count;

    public Task Entered => _entered.Task;
    public int Count => Volatile.Read(ref _count);

    public InputResult Send(InputTarget target)
    {
        Interlocked.Increment(ref _count);
        _entered.TrySetResult();
        if (!_release.Wait(TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException("The test did not release the blocking sink.");
        }
        return InputResult.Sent;
    }

    public void Release() => _release.Set();
}

sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "autoclicker-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        Directory.Delete(Path, recursive: true);
    }
}

static class TestWait
{
    public static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (!condition())
        {
            if (Stopwatch.GetTimestamp() >= deadline)
            {
                throw new TimeoutException("The expected condition was not reached in time.");
            }

            await Task.Delay(10);
        }
    }
}

static class Assert
{
    public static void True(bool condition, string? message = null)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message ?? "Expected condition to be true.");
        }
    }

    public static void False(bool condition, string? message = null) => True(!condition, message ?? "Expected condition to be false.");

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
        }
    }

    public static void Same(object expected, object actual)
    {
        if (!ReferenceEquals(expected, actual))
        {
            throw new InvalidOperationException("Expected both values to refer to the same object.");
        }
    }

    public static void Null(object? value)
    {
        if (value is not null)
        {
            throw new InvalidOperationException($"Expected null, got '{value}'.");
        }
    }

    public static void NotEmpty(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            throw new InvalidOperationException("Expected a non-empty string.");
        }
    }

    public static TException Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }

        throw new InvalidOperationException($"Expected exception '{typeof(TException).Name}'.");
    }

    public static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        if (!expected.SequenceEqual(actual))
        {
            throw new InvalidOperationException("Sequences differed.");
        }
    }
}
