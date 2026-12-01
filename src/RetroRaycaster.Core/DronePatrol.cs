using System;

namespace RetroRaycaster.Core;

internal sealed class DronePatrol(double startX, double startY, double endX, double endY)
{
    private readonly double length = Math.Abs(endX - startX) + Math.Abs(endY - startY);
    private readonly int stepX = Math.Sign(endX - startX);
    private readonly int stepY = Math.Sign(endY - startY);
    private double phase;

    public (double X, double Y) Advance(double elapsedSeconds)
    {
        // At one cell per second, a round trip takes twice the segment length.
        double period = 2 * length;
        phase = (phase + elapsedSeconds % period) % period;
        double distance = Math.Min(phase, period - phase);
        return (startX + distance * stepX, startY + distance * stepY);
    }
}
