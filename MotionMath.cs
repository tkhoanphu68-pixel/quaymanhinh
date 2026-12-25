using System;
using System.Drawing;

// Time-based curves from the approved demos. Independent of WinForms/paint.
internal static class MotionMath
{
    public const int PulseMs = 1500, PressMs = 55, ReleaseMs = 130, PageMs = 200, PageFadeMs = 100, ExitMs = 70;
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

    // Microsoft Fluent entrance curve: cubic-bezier(0,0,0,1).
    // Its time coordinate is u^3, so the exact inverse is a cube root.
    public static double EntranceEase(double t)
    {
        double u = Math.Cbrt(Math.Clamp(t, 0, 1));
        return u * u * (3 - 2 * u);
    }

    // Keep the user-approved page scale. One 200 ms timeline, with a quick
    // opacity handoff and a decelerating final approach to the resting size.
    public static (float scale, float opacity, float oldOpacity) Page(double t)
    {
        t = Math.Clamp(t, 0, 1);
        double size = EntranceEase(t);
        double fade = EntranceEase(t * PageMs / PageFadeMs);
        double old = 1 - Math.Min(1, t * PageMs / ExitMs);
        return ((float)(.946 + .054 * size), (float)fade, (float)(old * old));
    }
}

// Geometric description of the update ring, independent of the paint timer.
// Center angle avoids a discontinuity as the sweep expands or contracts.
internal readonly record struct UpdateRingFrame(double Center, double Sweep);

internal static class UpdateRingMotion
{
    public const int RotationMs = 1150, BreathingMs = 1450, EntryMs = 160, FinishMs = 260;
    const double Speed = 360.0 / RotationMs;

    public static UpdateRingFrame Spin(double elapsedMs)
    {
        double ms = Math.Max(0, elapsedMs);
        double center = -90 + (ms * Speed) % 360;
        // Both ends advance clockwise. Vary the arc length without changing
        // the radius or introducing a stop at the end of a revolution.
        double wave = .5 - .5 * Math.Cos(ms * 2 * Math.PI / BreathingMs);
        double arc = 86 + 146 * wave;
        double entry = MotionMath.Smooth(0, EntryMs, ms);
        return new(center, 360 + (arc - 360) * entry);
    }

    public static UpdateRingFrame Settle(UpdateRingFrame from, double elapsedMs)
    {
        double t = Math.Clamp(elapsedMs / FinishMs, 0, 1);
        double ease = 1 - Math.Pow(1 - t, 3);
        // Match the angular velocity at the beginning of the stop, then
        // ease it to zero while the two ends join into a perfect circle.
        return new(from.Center + Speed * FinishMs / 3 * ease,
                   from.Sweep + (360 - from.Sweep) * ease);
    }

    public static UpdateRingFrame Rest => new(-90, 360);
}
