namespace Autoclicker.Core;

public enum OutputMode
{
    Mouse,
    Keyboard
}

public readonly record struct InputTarget
{
    private readonly bool _isInitialized;

    private InputTarget(OutputMode mode, ClickButton mouseButton, ushort virtualKey)
    {
        Mode = mode;
        MouseButton = mouseButton;
        VirtualKey = virtualKey;
        _isInitialized = true;
    }

    public OutputMode Mode { get; }
    public ClickButton MouseButton { get; }
    public ushort VirtualKey { get; }

    public bool IsValid => _isInitialized && Mode switch
    {
        OutputMode.Mouse => Enum.IsDefined(MouseButton),
        OutputMode.Keyboard => KeyboardKeys.IsSupported(VirtualKey),
        _ => false
    };

    public static InputTarget Mouse(ClickButton button) => new(OutputMode.Mouse, button, 0);
    public static InputTarget Keyboard(ushort virtualKey) => new(OutputMode.Keyboard, default, virtualKey);
}

public enum InputResult
{
    Sent,
    NoExternalWindow,
    KeyAlreadyDown,
    ModifierHeld
}

public interface IInputSink
{
    InputResult Send(InputTarget target);
}
