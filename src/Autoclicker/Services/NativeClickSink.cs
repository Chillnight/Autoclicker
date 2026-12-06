using System.ComponentModel;
using System.Runtime.InteropServices;
using Autoclicker.Core;

namespace Autoclicker.Services;

public sealed class NativeClickSink : IInputSink
{
    private const nuint InputMarker = 0x4155434B;
    internal static bool IsOwnInput => (nuint)GetMessageExtraInfo() == InputMarker;
    private static readonly int InputSize = Marshal.SizeOf<Input>();
    private static readonly uint ProcessId = (uint)Environment.ProcessId;
    private readonly Input[] left = CreatePair(0x0002, 0x0004);
    private readonly Input[] right = CreatePair(0x0008, 0x0010);
    private readonly Input[] middle = CreatePair(0x0020, 0x0040);

    public InputResult Send(InputTarget target)
    {
        if (target.Mode == OutputMode.Keyboard)
            return SendKeyboard(target.VirtualKey, GetExternalForeground, IsDown, Insert);

        var inputs = target.MouseButton switch
        {
            ClickButton.Left => left,
            ClickButton.Right => right,
            ClickButton.Middle => middle,
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
        SendPair(inputs, Insert);
        return InputResult.Sent;
    }

    internal static nint GetExternalForeground()
    {
        var window = GetForegroundWindow();
        return window != 0 && GetWindowThreadProcessId(window, out var owner) != 0 && owner != ProcessId ? window : 0;
    }

    internal static bool ModifiersHeld() => ModifiersHeld(IsDown);

    private static bool ModifiersHeld(Func<int, bool> isDown) =>
        isDown(0x10) || isDown(0x11) || isDown(0x12) || isDown(0x5B) || isDown(0x5C);

    private static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    private static uint Insert(Input[] inputs) => SendInput((uint)inputs.Length, inputs, InputSize);

    internal static InputResult SendKeyboard(ushort key, Func<nint> foregroundWindow, Func<int, bool> isDown,
        Func<Input[], uint> insert)
    {
        var foreground = foregroundWindow();
        if (foreground == 0) return InputResult.NoExternalWindow;
        if (ModifiersHeld(isDown)) return InputResult.ModifierHeld;
        if (isDown(key)) return InputResult.KeyAlreadyDown;
        if (foregroundWindow() != foreground) return InputResult.NoExternalWindow;
        SendPair(CreateKeyPair(key), insert);
        return InputResult.Sent;
    }

    private static void SendPair(Input[] inputs, Func<Input[], uint> insert)
    {
        var sent = insert(inputs);
        if (sent == 2) return;
        var error = Marshal.GetLastWin32Error();
        // Release only if Windows inserted the matching press.
        if (sent == 1) insert([inputs[1]]);
        throw new Win32Exception(error, "SendInput failed. Windows may block input to elevated applications.");
    }

    private static Input[] CreateKeyPair(ushort key) =>
    [
        CreateKeyEvent(key, 0),
        CreateKeyEvent(key, 0x0002)
    ];

    private static Input CreateKeyEvent(ushort key, uint flags) => new()
    {
        Type = 1,
        Data = new InputUnion
        {
            Keyboard = new KeyboardInput
            {
                VirtualKey = key,
                Flags = flags | (key is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2E ? 0x0001u : 0),
                ExtraInfo = InputMarker
            }
        }
    };

    private static Input[] CreatePair(uint down, uint up) =>
    [
        new() { Data = new InputUnion { Mouse = new MouseInput { Flags = down, ExtraInfo = InputMarker } } },
        new() { Data = new InputUnion { Mouse = new MouseInput { Flags = up, ExtraInfo = InputMarker } } }
    ];

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public nuint ExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public nuint ExtraInfo;
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
    [DllImport("user32.dll")]
    private static extern nint GetMessageExtraInfo();
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
