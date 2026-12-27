using System;
using System.Runtime.InteropServices;
internal static class Hardware
{
    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter,int type,IntPtr module,uint flags,
        IntPtr levels,uint count,uint sdk,out IntPtr device,out int level,out IntPtr context);
    internal static readonly bool Accelerated = Probe();
    static bool Probe()
    {
        IntPtr device=IntPtr.Zero,ctx=IntPtr.Zero;
        try
        {
            return Environment.GetEnvironmentVariable("SCREENREC_CPU")!="1" &&
                D3D11CreateDevice(IntPtr.Zero,1,IntPtr.Zero,32,IntPtr.Zero,0,7,out device,out _,out ctx)>=0;
        }
        catch {return false;}
        finally {if(ctx!=IntPtr.Zero) Marshal.Release(ctx); if(device!=IntPtr.Zero) Marshal.Release(device);}
    }
    public static readonly bool Motion = Accelerated && System.Windows.Forms.SystemInformation.IsMenuAnimationEnabled;
}
