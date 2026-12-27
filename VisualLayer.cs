using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class VisualLayer
{
    [DllImport("Visuals.dll")] static extern IntPtr OpenLayer(IntPtr hwnd,int w,int h,int kind,IntPtr pixels,IntPtr previous);
    [DllImport("Visuals.dll")] internal static extern int StepBanner(IntPtr layer,float amount,float height);
    [DllImport("Visuals.dll")] static extern void CloseLayer(IntPtr layer);
    public static void Close(ref IntPtr layer)
    {
        if(layer!=IntPtr.Zero){CloseLayer(layer);layer=IntPtr.Zero;}
    }
    public static IntPtr Open(Control host,int mode,Bitmap pixels=null,Bitmap previous=null)
    {
        if(!Hardware.Accelerated||Program.SmokeTest||host.IsDisposed)return IntPtr.Zero;
        BitmapData a=null,b=null;
        try
        {
            var r=new Rectangle(Point.Empty,pixels?.Size??host.ClientSize);
            if(previous!=null && previous.Size!=r.Size)return IntPtr.Zero;
            a=pixels?.LockBits(r,ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            b=previous?.LockBits(r,ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            if((a!=null && a.Stride!=4*r.Width)||(b!=null && b.Stride!=4*r.Width))return IntPtr.Zero;
            return OpenLayer(host.Handle,r.Width,r.Height,mode,a?.Scan0??IntPtr.Zero,b?.Scan0??IntPtr.Zero);
        }
        catch{return IntPtr.Zero;}
        finally{if(b!=null)previous.UnlockBits(b);if(a!=null)pixels.UnlockBits(a);}
    }
}

internal sealed class BrandMark:Control
{
    IntPtr layer;
    public BrandMark(){DoubleBuffered=true;TabStop=false;AccessibleName="ScreenRec";}
    protected override void OnHandleDestroyed(EventArgs e){VisualLayer.Close(ref layer);base.OnHandleDestroyed(e);}
    protected override void OnPaintBackground(PaintEventArgs e)=>Theme.FillBg(e.Graphics,ClientRectangle,Theme.Bg);
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        if(!Theme.SnapshotMatte.HasValue && !printing)
        {
            if(layer==IntPtr.Zero)layer=VisualLayer.Open(this,2);
            if(layer!=IntPtr.Zero)return;
        }
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var p=new Pen(Color.White,2);
        g.DrawRectangle(p,3,14,37,26);
        g.DrawLine(p,21,40,21,46);g.DrawLine(p,13,46,30,46);
        g.DrawEllipse(p,14,20,14,14);g.FillEllipse(Brushes.White,18,24,6,6);
        using var f=new Font("Segoe UI Light",32,FontStyle.Regular,GraphicsUnit.Pixel);
        using var fmt=new StringFormat{LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap};
        g.DrawString("ScreenRec",f,Brushes.White,new RectangleF(52,0,Width-52,Height),fmt);
    }
    bool printing;
    protected override void WndProc(ref Message m)
    {
        bool old=printing;
        if(m.Msg==0x317 || m.Msg==0x318)printing=true;
        try{base.WndProc(ref m);}finally{printing=old;}
    }
}
