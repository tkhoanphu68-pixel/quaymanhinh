using System;
using System.Drawing;

// Time-based curves from the approved demos. Independent of WinForms/paint.
internal static class MotionMath
{
    public const int PulseMs = 1500, PressMs = 55, ReleaseMs = 130, PageMs = 1500, ExitMs = 110;
    public const int PulseFrames = 96;

    // Two opaque mattes: black contains premultiplied RGB, white adds
    // (1-alpha). Max channel coverage also tolerates GDI ClearType edges.
    public static byte RecoverAlpha(int b, int g, int r, int wb, int wg, int wr)
    {
        int uncovered = Math.Min(wb-b, Math.Min(wg-g, wr-r));
        return (byte)Math.Clamp(Math.Max(Math.Max(b,Math.Max(g,r)), 255-uncovered), 0, 255);
    }

    public static double Smooth(double a, double b, double x)
    {
        double q = Math.Clamp((x - a) / (b - a), 0, 1);
        return q * q * (3 - 2 * q);
    }

    public static (double radius, double peak, double sigma, double alpha) Pulse(double t)
    {
        double ex = 1 - Math.Pow(1 - Math.Clamp((t - .045) / .955, 0, 1), 4.6);
        return (.60 + .90 * ex, .53 * Smooth(.11, .46, t), .39 - .085 * ex,
            .17 * Smooth(0, .055, t) * (1 - Smooth(.13, 1, t)));
    }

    public static double Profile(double u, double peak, double sigma) =>
        Math.Exp(-.5 * Math.Pow((u - peak) / sigma, 2)) * (1 - Smooth(.76, 1, u));

    // 3-D rotation and camera projection, with the rectangle center as pivot.
    // GDI+ consumes three projected corners (small-angle affine approximation).
    public static PointF Project(float x, float y, Size size, Point anchor, double amount)
    {
        double nx = Math.Clamp(2.0 * anchor.X / Math.Max(1, size.Width) - 1, -1, 1);
        double ny = Math.Clamp(2.0 * anchor.Y / Math.Max(1, size.Height) - 1, -1, 1);
        double ax = -ny * 3.2 * amount * Math.PI / 180;
        double ay = nx * 2.7 * amount * Math.PI / 180;
        double cx = size.Width / 2.0, cy = size.Height / 2.0;
        double sx = (x - cx) * (1 - .006 * amount), sy = (y - cy) * (1 - .006 * amount);
        double rx = sx * Math.Cos(ay), z = -sx * Math.Sin(ay);
        double ry = sy * Math.Cos(ax) - z * Math.Sin(ax);
        z = sy * Math.Sin(ax) + z * Math.Cos(ax) - 9 * amount;
        double k = 720 / (720 - z);
        return new PointF((float)(cx + rx * k), (float)(cy + ry * k));
    }

    // One continuous ease-out, faster at the beginning and without the
    // velocity discontinuities of the old piecewise-linear keyframes.
    public static (float scale, float opacity, float oldOpacity) Page(double t)
    {
        t = Math.Clamp(t, 0, 1);
        double remain = 1 - t;
        double size = 1 - Math.Pow(remain, 7.5);
        double fade = 1 - Math.Pow(remain, 10);
        double old = 1 - Math.Min(1, t * PageMs / ExitMs);
        return ((float)(.946 + .054 * size), (float)fade, (float)(old * old));
    }
}
