using System.Runtime.InteropServices;

namespace sutty.Platform.Mac.WebKit;

/// <summary>
/// A completion handler block with two object arguments: a result and an NSError. It captures
/// only a GCHandle, so the runtime copies it bitwise and no copy or dispose helper is needed.
/// The receiver must call it exactly once, which is what WebKit promises.
/// </summary>
internal static unsafe class CompletionBlock
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Descriptor
    {
        public nuint Reserved;
        public nuint Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Literal
    {
        public nint Class;
        public int Flags;
        public int Reserved;
        public delegate* unmanaged<Literal*, nint, nint, void> Invoke;
        public Descriptor* Descriptor;
        public nint Handler;
    }

    private static readonly nint StackBlockClass = NativeLibrary.GetExport(
        NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteStackBlock");

    private static readonly Descriptor* SharedDescriptor = CreateDescriptor();

    private static Descriptor* CreateDescriptor()
    {
        var descriptor = (Descriptor*)NativeMemory.AllocZeroed((nuint)sizeof(Descriptor));
        descriptor->Size = (nuint)sizeof(Literal);
        return descriptor;
    }

    /// <summary>
    /// Pass a block for <paramref name="handler"/> to <paramref name="use"/>. The callee copies
    /// it, so the block itself only has to live for the call.
    /// </summary>
    public static void Pass(Action<nint, nint> handler, Action<nint> use)
    {
        var literal = new Literal
        {
            Class = StackBlockClass,
            Invoke = &OnInvoke,
            Descriptor = SharedDescriptor,
            Handler = GCHandle.ToIntPtr(GCHandle.Alloc(handler)),
        };
        use((nint)(&literal));
    }

    /// <summary>Call a block received from WebKit that takes one integer.</summary>
    public static void Call(nint block, nint value) =>
        ((delegate* unmanaged<nint, nint, void>)((Literal*)block)->Invoke)(block, value);

    [UnmanagedCallersOnly]
    private static void OnInvoke(Literal* block, nint result, nint error)
    {
        var handle = GCHandle.FromIntPtr(block->Handler);
        var handler = (Action<nint, nint>?)handle.Target;
        handle.Free();
        try { handler?.Invoke(result, error); }
        catch (Exception) { } // An exception must never unwind through WebKit.
    }
}
