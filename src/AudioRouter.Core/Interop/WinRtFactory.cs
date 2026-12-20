using System.Runtime.InteropServices;

namespace AudioRouter.Core.Interop;

internal static class WinRtFactory
{
    [DllImport("combase.dll", PreserveSig = false)]
    private static extern void RoGetActivationFactory(
        IntPtr activatableClassId,
        ref Guid iid,
        out IntPtr factory);

    public static object? GetFactory(string runtimeClassName, Guid iid)
    {
        var classNameHandle = HString.Create(runtimeClassName);
        try
        {
            RoGetActivationFactory(classNameHandle, ref iid, out var pFactory);
            if (pFactory == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return Marshal.GetObjectForIUnknown(pFactory);
            }
            finally
            {
                Marshal.Release(pFactory);
            }
        }
        finally
        {
            HString.Delete(classNameHandle);
        }
    }
}

public static class ComThread
{
    private const int RpcEChangedMode = unchecked((int)0x80010106);

    [DllImport("combase.dll")]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll")]
    private static extern void RoUninitialize();

    // Initializes the current thread as MTA. Returns true when this call owns the uninitialize.
    public static bool EnsureMta()
    {
        var hr = RoInitialize(1);
        if (hr >= 0)
        {
            return true;
        }

        if (hr != RpcEChangedMode)
        {
            Marshal.ThrowExceptionForHR(hr);
        }

        return false;
    }

    public static void Uninitialize()
    {
        RoUninitialize();
    }
}
