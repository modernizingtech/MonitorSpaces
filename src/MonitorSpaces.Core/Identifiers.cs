namespace MonitorSpaces.Core;

public readonly record struct MonitorId(string Value)
{
    public override string ToString() => Value;
}

public readonly record struct WindowId(long Value)
{
    public static WindowId FromIntPtr(nint value) => new(value.ToInt64());

    public nint ToIntPtr() => new(Value);

    public override string ToString() => $"0x{Value:X}";
}

