using System;
using System.Collections.Generic;

namespace RetroRaycaster.Core;

public enum WallSide { Vertical, Horizontal }
public enum LevelOutcome { InProgress, Completed, AlarmTriggered }

/// <summary>The entry point into the wall is origin + direction * T.</summary>
public readonly record struct RayHit(int CellX, int CellY, WallSide Side, double T)
{
    internal double TextureOffset { get; init; }
}

/// <summary>A grid of unit cells. X increases rightward and Y downward.</summary>
public sealed class GridMap
{
    private readonly int[,] materials;
    private readonly WallTexture[] textures = [];
    private readonly Dictionary<(int X, int Y), SlidingDoor> doors = [];
    private readonly int doorMaterial;
    private readonly WorldSprite[] objects = [];
    private int exitIndex = -1;
    public bool IsExitActive => exitIndex >= 0 && CollectedEnergyCells == TotalEnergyCells;
    public const double AlarmThresholdSeconds = 3;
    private double exposureRoundingError;
    public double ExposureSeconds { get; private set; }
    public LevelOutcome Outcome { get; private set; }
    public bool IsCompleted => Outcome == LevelOutcome.Completed;
    public int TotalEnergyCells { get; }
    public int CollectedEnergyCells { get; private set; }
    public ReadOnlySpan<WorldSprite> Objects => objects.AsSpan(0, objects.Length - CollectedEnergyCells);
    public int Width => materials.GetLength(1);
    public int Height => materials.GetLength(0);

    internal Bounds? ObstacleAt(int x, int y)
    {
        int material = materials[y, x];
        if (material == 0) return null;
        return material == doorMaterial ? doors[(x, y)].Panel : new Bounds(x, y, x + 1, y + 1);
    }

    internal WallTexture? TextureAtWall(int x, int y) =>
        textures.Length == 0 ? null : textures[materials[y, x] - 1];

    /// <param name="solidCells">Rows indexed by [y, x]. True denotes a wall.</param>
    public GridMap(bool[,] solidCells)
    {
        ArgumentNullException.ThrowIfNull(solidCells);
        if (solidCells.GetLength(0) == 0 || solidCells.GetLength(1) == 0)
            throw new ArgumentException("The grid must contain at least one row and column.", nameof(solidCells));

        materials = new int[solidCells.GetLength(0), solidCells.GetLength(1)];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                materials[y, x] = solidCells[y, x] ? 1 : 0;
    }

    /// <summary>Zero denotes empty space. Positive IDs select textures starting at one.</summary>
    public GridMap(int[,] materialIds, WallTexture[] textures) : this(materialIds, textures, 0) { }

    internal GridMap(int[,] materialIds, WallTexture[] textures, int doorMaterial, WorldSprite[]? objects = null,
        int exitIndex = -1)
    {
        ArgumentNullException.ThrowIfNull(materialIds);
        ArgumentNullException.ThrowIfNull(textures);
        if (materialIds.Length == 0)
            throw new ArgumentException("The grid must contain at least one cell.", nameof(materialIds));
        materials = (int[,])materialIds.Clone();
        this.doorMaterial = doorMaterial;
        this.objects = objects ?? [];
        this.exitIndex = exitIndex;
        foreach (var sprite in this.objects)
            if (sprite.IsEnergyCell) TotalEnergyCells++;
        if (IsExitActive) LightExit();
        this.textures = (WallTexture[])textures.Clone();
        foreach (var texture in this.textures)
            ArgumentNullException.ThrowIfNull(texture);
        foreach (int id in materials)
            if (id < 0 || id > textures.Length)
                throw new ArgumentOutOfRangeException(nameof(materialIds), "Unknown material ID.");

        if (doorMaterial == 0) return;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (materials[y, x] == doorMaterial)
                {
                    int vertical = WallAt(x, y - 1) + WallAt(x, y + 1);
                    int horizontal = WallAt(x - 1, y) + WallAt(x + 1, y);
                    doors.Add((x, y), new SlidingDoor(x, y, vertical >= horizontal));
                }
    }

    private int WallAt(int x, int y) =>
        x >= 0 && x < Width && y >= 0 && y < Height && materials[y, x] > 0 && materials[y, x] != doorMaterial ? 1 : 0;

    public void UpdateDoors(PlayerState player, double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        foreach (var door in doors.Values)
            door.Update(player, elapsedSeconds);
    }

    public void UpdateDrones(double elapsedSeconds) => UpdateDrones(null, elapsedSeconds);

    public void UpdateDrones(PlayerState? player, double elapsedSeconds)
        => UpdateDroneSensorsAndPatrols(player, elapsedSeconds);

    private bool UpdateDroneSensorsAndPatrols(PlayerState? player, double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        if (Outcome != LevelOutcome.InProgress) return false;
        bool anyAlert = false;
        for (int i = 0; i < Objects.Length; i++)
        {
            var sprite = objects[i];
            if (sprite.Patrol is not DronePatrol patrol) continue;
            bool detected = player is PlayerState target && DetectsPlayer(sprite, target);
            sprite = sprite.WithDroneAlert(detected);
            if (detected)
            {
                anyAlert = true;
                objects[i] = sprite;
                continue;
            }
            var (x, y) = patrol.Advance(elapsedSeconds);
            objects[i] = sprite with { X = x, Y = y };
        }
        return anyAlert;
    }

    public PlayerState Tick(PlayerState player, MovementInput input, double elapsedSeconds)
    {
        if (Outcome != LevelOutcome.InProgress) return player;
        UpdateDoors(player, elapsedSeconds);
        player = PlayerMovement.Update(this, player, input, elapsedSeconds);
        if (UpdateDroneSensorsAndPatrols(player, elapsedSeconds))
        {
            // Carry rounding error forward so sixty 0.05-second ticks reach the threshold.
            double delta = elapsedSeconds - exposureRoundingError;
            double sum = ExposureSeconds + delta;
            exposureRoundingError = (sum - ExposureSeconds) - delta;
            ExposureSeconds = Math.Min(sum, AlarmThresholdSeconds);
        }
        else
        {
            ExposureSeconds = 0;
            exposureRoundingError = 0;
        }
        CollectEnergyCells(player);
        if (!TryCompleteLevel(player) && ExposureSeconds >= AlarmThresholdSeconds)
            Outcome = LevelOutcome.AlarmTriggered;
        return player;
    }

    private bool DetectsPlayer(WorldSprite drone, PlayerState player)
    {
        const double range = 6;
        double dx = player.X - drone.X;
        double dy = player.Y - drone.Y;
        if (dx == 0 && dy == 0) return true;
        if (dx * dx + dy * dy > range * range) return false;
        // The unnormalized direction places the player's center at T = 1.
        return CastRay(drone.X, drone.Y, dx, dy) is not { T: < 1 };
    }

    /// <summary>Removes energy cells in the grid cell containing the player's center.</summary>
    public bool CollectEnergyCells(PlayerState player)
    {
        if (CollectedEnergyCells == TotalEnergyCells) return false;
        double cellX = Math.Floor(player.X);
        double cellY = Math.Floor(player.Y);
        var active = Objects;
        int kept = 0;
        for (int i = 0; i < active.Length; i++)
        {
            var sprite = active[i];
            if (sprite.IsEnergyCell && Math.Floor(sprite.X) == cellX && Math.Floor(sprite.Y) == cellY)
                continue;
            if (kept != i) objects[kept] = sprite;
            if (i == exitIndex) exitIndex = kept;
            kept++;
        }
        CollectedEnergyCells += active.Length - kept;
        if (IsExitActive) LightExit();
        return kept != active.Length;
    }

    private void LightExit() =>
        objects[exitIndex] = objects[exitIndex] with { Texture = WorldSprite.ActiveExitTexture };

    public bool TryCompleteLevel(PlayerState player)
    {
        if (Outcome != LevelOutcome.InProgress || !IsExitActive) return false;
        var exit = objects[exitIndex];
        if (Math.Floor(player.X) != Math.Floor(exit.X) || Math.Floor(player.Y) != Math.Floor(exit.Y))
            return false;
        Outcome = LevelOutcome.Completed;
        return true;
    }

    /// <summary>
    /// Finds the first wall entered, or returns null for an outside origin, a zero
    /// direction, or a ray that leaves the map. Directions need not have unit length.
    /// The origin belongs to cell (floor(x), floor(y)) and may lie in a doorway.
    /// At a corner the ray enters only the diagonal cell and reports its vertical side.
    /// </summary>
    public RayHit? CastRay(double originX, double originY, double directionX, double directionY) =>
        Trace(originX, originY, directionX, directionY, double.PositiveInfinity, targetDoorCells: false);

    /// <summary>Toggles the first visible door within 1.5 grid units of the player.</summary>
    public bool TryToggleDoor(PlayerState player)
    {
        if (doorMaterial == 0) return false;
        var (dy, dx) = Math.SinCos(player.Angle);
        var hit = Trace(player.X, player.Y, dx, dy, 1.5, targetDoorCells: true);
        if (hit is not RayHit cell) return false;
        if (!doors.TryGetValue((cell.CellX, cell.CellY), out var door)) return false;
        door.Reverse();
        return true;
    }

    private RayHit? Trace(double originX, double originY, double directionX, double directionY,
        double maxDistance, bool targetDoorCells)
    {
        if (!double.IsFinite(originX) || !double.IsFinite(originY) ||
            !double.IsFinite(directionX) || !double.IsFinite(directionY))
            throw new ArgumentException("Ray coordinates and direction must be finite.");

        if (originX < 0 || originX >= Width || originY < 0 || originY >= Height ||
            (directionX == 0 && directionY == 0))
            return null;

        int x = (int)originX;
        int y = (int)originY;
        int stepX = Math.Sign(directionX);
        int stepY = Math.Sign(directionY);
        double nextX = CrossingTime(x, originX, directionX);
        double nextY = CrossingTime(y, originY, directionY);

        WallSide side = WallSide.Vertical;
        double entry = 0;
        bool atOrigin = true;
        while (true)
        {
            int material = materials[y, x];
            if (material != 0)
            {
                if (material != doorMaterial && atOrigin)
                    throw new ArgumentException("A moving ray must start outside walls.");
                if (material != doorMaterial || targetDoorCells)
                    return new RayHit(x, y, side, entry);
                var hit = doors[(x, y)].Intersect(originX, originY, directionX, directionY);
                if (hit.HasValue) return hit;
            }

            bool crossX = stepX != 0 && (stepY == 0 || nextX <= nextY);
            bool crossY = stepY != 0 && (stepX == 0 || nextY <= nextX);
            double t = crossX ? nextX : nextY;
            if (t > maxDistance) return null;

            if (crossX) x += stepX;
            if (crossY) y += stepY;
            if (x < 0 || x >= Width || y < 0 || y >= Height)
                return null;
            side = crossX ? WallSide.Vertical : WallSide.Horizontal;
            entry = t;
            atOrigin = false;

            // Compute from the original ray to avoid accumulating rounding at corners.
            if (crossX) nextX = CrossingTime(x, originX, directionX);
            if (crossY) nextY = CrossingTime(y, originY, directionY);
        }
    }

    private static double CrossingTime(int cell, double origin, double direction)
    {
        if (direction == 0) return double.PositiveInfinity;
        int boundary = direction > 0 ? cell + 1 : cell;
        return (boundary - origin) / direction;
    }
}
