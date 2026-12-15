namespace Glacier.Mobile.Rendering.Metal;

using System;
using System.Runtime.InteropServices;

internal static unsafe partial class MetalLayerInterop
{
    private const string ObjCRuntime = "/usr/lib/libobjc.A.dylib";
    private const string MetalFramework = "/System/Library/Frameworks/Metal.framework/Metal";

    [StructLayout(LayoutKind.Sequential)]
    public struct CGSize
    {
        public double Width;
        public double Height;
    }

    [LibraryImport(MetalFramework)]
    public static partial IntPtr MTLCreateSystemDefaultDevice();

    [LibraryImport(ObjCRuntime, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjCRuntime, EntryPoint = "objc_msgSend")]
    public static partial IntPtr objc_msgSend_IntPtr(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCRuntime, EntryPoint = "objc_msgSend")]
    public static partial void objc_msgSend_Void(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCRuntime, EntryPoint = "objc_msgSend")]
    public static partial void objc_msgSend_IntPtrArg(IntPtr receiver, IntPtr selector, IntPtr arg);

    [LibraryImport(ObjCRuntime, EntryPoint = "objc_msgSend")]
    public static partial void objc_msgSend_NuintArg(IntPtr receiver, IntPtr selector, nuint arg);

    [LibraryImport(ObjCRuntime, EntryPoint = "objc_msgSend")]
    public static partial void objc_msgSend_DoubleArg(IntPtr receiver, IntPtr selector, double arg);

    [LibraryImport(ObjCRuntime, EntryPoint = "objc_msgSend")]
    public static partial void objc_msgSend_BoolArg(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool arg);

    [LibraryImport(ObjCRuntime, EntryPoint = "objc_msgSend")]
    public static partial void objc_msgSend_CGSize(IntPtr receiver, IntPtr selector, CGSize size);
}
