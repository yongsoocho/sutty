using System.Runtime.InteropServices;

namespace sutty.Platform.Mac.WebKit;

/// <summary>
/// The Objective-C runtime calls the web view needs. Calling the runtime directly keeps the
/// project on plain net10.0 and adds no package to the bundle.
/// </summary>
internal static unsafe partial class ObjectiveC
{
    private const string Runtime = "/usr/lib/libobjc.A.dylib";

    static ObjectiveC()
    {
        NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        NativeLibrary.Load("/System/Library/Frameworks/WebKit.framework/WebKit");
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Rectangle(double X, double Y, double Width, double Height);

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getClass(string name);

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getProtocol(string name);

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint sel_registerName(string name);

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint objc_allocateClassPair(nint superclass, string name, nuint extraBytes);

    [LibraryImport(Runtime)]
    internal static partial void objc_registerClassPair(nint type);

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool class_addMethod(nint type, nint selector, void* implementation, string encoding);

    [LibraryImport(Runtime)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool class_addProtocol(nint type, nint protocol);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SuperReceiver(nint Receiver, nint Superclass);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSendSuper")]
    private static partial nint SendSuper(SuperReceiver* receiver, nint selector, nint first);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint first);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint first, nint second);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint first, nint second, nint third);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint first, nint second, nint third, nint fourth);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, Rectangle frame, nint second);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial void Send(nint receiver, nint selector, double value);

    internal static nint Class(string name) => Required(objc_getClass(name), name);

    internal static nint Selector(string name) => sel_registerName(name);

    internal static nint Call(nint receiver, string selector) => Send(receiver, Selector(selector));

    internal static nint Call(nint receiver, string selector, nint first) =>
        Send(receiver, Selector(selector), first);

    internal static nint Call(nint receiver, string selector, nint first, nint second) =>
        Send(receiver, Selector(selector), first, second);

    internal static nint Call(nint receiver, string selector, nint first, nint second, nint third) =>
        Send(receiver, Selector(selector), first, second, third);

    internal static nint Call(nint receiver, string selector, nint first, nint second, nint third, nint fourth) =>
        Send(receiver, Selector(selector), first, second, third, fourth);

    internal static nint Call(nint receiver, string selector, Rectangle frame, nint second) =>
        Send(receiver, Selector(selector), frame, second);

    internal static void Call(nint receiver, string selector, double value) =>
        Send(receiver, Selector(selector), value);

    /// <summary>The implementation of <paramref name="superclass"/>, from an overriding method.</summary>
    internal static nint CallSuper(nint receiver, nint superclass, nint selector, nint first)
    {
        var target = new SuperReceiver(receiver, superclass);
        return SendSuper(&target, selector, first);
    }

    /// <summary>BOOL is one byte. The rest of the return register is undefined.</summary>
    internal static bool IsTrue(nint result) => (byte)result != 0;

    internal static nint New(string type) => Call(Call(Class(type), "alloc"), "init");

    internal static void Release(nint value)
    {
        if (value != 0)
            Call(value, "release");
    }

    internal static void AddProtocol(nint type, string name)
    {
        // The runtime omits protocols no loaded binary refers to. WebKit checks selectors, not this.
        if (objc_getProtocol(name) is not 0 and var protocol)
            class_addProtocol(type, protocol);
    }

    internal static void AddMethod(nint type, string selector, void* implementation, string encoding)
    {
        if (!class_addMethod(type, Selector(selector), implementation, encoding))
            throw new InvalidOperationException($"Could not add the method {selector}.");
    }

    /// <summary>An autoreleased NSString.</summary>
    internal static nint Text(string value)
    {
        fixed (char* characters = value)
            return Call(Class("NSString"), "stringWithCharacters:length:", (nint)characters, value.Length);
    }

    internal static string? ReadText(nint value, int maximumLength)
    {
        if (value == 0 || !IsTrue(Call(value, "isKindOfClass:", Class("NSString"))))
            return null;
        var length = Call(value, "length");
        if (length < 0 || length > maximumLength)
            return null;
        return Marshal.PtrToStringUTF8(Call(value, "UTF8String"));
    }

    /// <summary>An autoreleased NSData holding a copy.</summary>
    internal static nint Data(ReadOnlySpan<byte> value)
    {
        fixed (byte* bytes = value)
            return Call(Class("NSData"), "dataWithBytes:length:", (nint)bytes, value.Length);
    }

    internal static byte[] ReadData(nint value)
    {
        if (value == 0)
            return [];
        var length = checked((int)Call(value, "length"));
        return length == 0 ? [] : new ReadOnlySpan<byte>((void*)Call(value, "bytes"), length).ToArray();
    }

    /// <summary>Run work with its own autorelease pool, for calls that do not come from AppKit.</summary>
    internal static T Pooled<T>(Func<T> work)
    {
        var pool = New("NSAutoreleasePool");
        try { return work(); }
        finally { Call(pool, "drain"); }
    }

    private static nint Required(nint value, string name) =>
        value != 0 ? value : throw new InvalidOperationException($"{name} is not available on this Mac.");
}
