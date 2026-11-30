using System;

namespace RetroRaycaster.Core;

internal readonly record struct Bounds(double Left, double Top, double Right, double Bottom)
{
    // Half-width of the player's disk at the closest point of a perpendicular interval.
    public static double CircleReach(double across, double min, double max)
    {
        double radius = PlayerMovement.Radius;
        if (across <= min - radius || across >= max + radius) return 0;
        double gap = Math.Max(0, Math.Max(min - across, across - max));
        return Math.Sqrt(Math.Max(0, radius * radius - gap * gap));
    }

    public bool OverlapsPlayer(double x, double y)
    {
        double reach = CircleReach(y, Top, Bottom);
        return reach > 0 && x > Left - reach && x < Right + reach;
    }
}

internal sealed class SlidingDoor(int x, int y, bool vertical)
{
    private const double TravelSeconds = 0.75;
    private double opening;
    private bool towardOpen;

    public void Reverse() => towardOpen = !towardOpen;

    public Bounds? Panel => PanelAt(opening);

    private Bounds? PanelAt(double fraction) => fraction == 1 ? null : vertical
        ? new Bounds(x + 0.4375, y + fraction, x + 0.5625, y + 1)
        : new Bounds(x + fraction, y + 0.4375, x + 1, y + 0.5625);

    public void Update(PlayerState player, double seconds)
    {
        double next = Math.Clamp(opening + (towardOpen ? seconds : -seconds) / TravelSeconds, 0, 1);
        // During closure each rectangle contains every earlier visible rectangle in this tick.
        if (next < opening && PanelAt(next) is Bounds swept && swept.OverlapsPlayer(player.X, player.Y))
            towardOpen = true;
        else
            opening = next;
    }

    public RayHit? Intersect(double ox, double oy, double dx, double dy)
    {
        if (Panel is not Bounds b ||
            !Interval(ox, dx, b.Left, b.Right, out double nearX, out double farX) ||
            !Interval(oy, dy, b.Top, b.Bottom, out double nearY, out double farY))
            return null;
        double t = Math.Max(0, Math.Max(nearX, nearY));
        if (t > Math.Min(farX, farY)) return null;
        var side = nearX >= nearY ? WallSide.Vertical : WallSide.Horizontal;
        return new RayHit(x, y, side, t) { TextureOffset = (side == WallSide.Vertical) == vertical ? opening : 0 };
    }

    private static bool Interval(double origin, double direction, double min, double max,
        out double near, out double far)
    {
        if (direction == 0)
        {
            near = double.NegativeInfinity;
            far = double.PositiveInfinity;
            return origin >= min && origin <= max;
        }
        near = (min - origin) / direction;
        far = (max - origin) / direction;
        if (direction < 0) (near, far) = (far, near);
        return true;
    }
}
