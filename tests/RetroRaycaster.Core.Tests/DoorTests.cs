using System;
using System.IO;
using System.Text.Json;
using Xunit;

namespace RetroRaycaster.Core.Tests;

public class DoorTests
{
    private static readonly WallTexture Wall = new(new uint[,] { { 0xFF808080 } });
    private static readonly MovementInput Forward = new(1, 0, 0);

    private static (GridMap Map, PlayerState Spawn) Load(params string[] rows)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new { rows, spawn = new { x = 0.5, y = 0.5, angleDegrees = 0 } });
        using var stream = new MemoryStream(json);
        return LevelLoader.Load(stream, Wall, Wall);
    }

    [Fact]
    public void DoorBlocksUntilOpenedAndCanBeClosedFromOtherSide()
    {
        var (map, spawn) = Load("..D..B");
        Assert.Equal(2, map.CastRay(spawn.X, spawn.Y, 1, 0)?.CellX);
        var blocked = PlayerMovement.Update(map, spawn, Forward, 1);
        Assert.Equal(2.4375 - PlayerMovement.Radius, blocked.X, 10);

        Assert.True(map.TryToggleDoor(spawn)); // Exactly 1.5 units to the doorway cell.
        map.UpdateDoors(spawn, 0.75);
        Assert.Equal(5, map.CastRay(spawn.X, spawn.Y, 1, 0)?.CellX);
        var across = PlayerMovement.Update(map, spawn, Forward, 1) with { Angle = Math.PI };
        Assert.Equal(3.5, across.X, 10);

        Assert.True(map.TryToggleDoor(across));
        map.UpdateDoors(across, 0.75);
        Assert.Equal(2, map.CastRay(across.X, across.Y, -1, 0)?.CellX);
        Assert.Equal(2.5625 + PlayerMovement.Radius, PlayerMovement.Update(map, across, Forward, 1).X, 10);
    }

    [Theory]
    [InlineData("...D.")] // Beyond reach.
    [InlineData(".BD.")] // A brick wall hides a door within reach.
    public void UnreachableDoorRemainsClosed(string row)
    {
        var (map, spawn) = Load(row);
        Assert.False(map.TryToggleDoor(spawn));
        Assert.Equal(row.IndexOf('D'), map.CastRay(row.Length - 0.5, 0.5, -1, 0)?.CellX);
    }

    [Fact]
    public void RangeIsMeasuredAlongTheViewRay()
    {
        var (map, spawn) = Load("....", "..D.");
        Assert.False(map.TryToggleDoor(spawn with { Angle = Math.PI / 6 }));
        Assert.Equal(2, map.CastRay(spawn.X, spawn.Y, Math.Cos(Math.PI / 6), 0.5)?.CellX);
    }

    [Fact]
    public void PartialOpeningAndReversalMoveTheLeadingEdgeContinuously()
    {
        var (map, spawn) = Load("..D..B");
        Assert.True(map.TryToggleDoor(spawn));
        map.UpdateDoors(spawn, 0.375);
        void CheckEdge(double edge)
        {
            Assert.Equal(5, map.CastRay(0.5, edge - 0.001, 1, 0)?.CellX);
            var hit = map.CastRay(0.5, edge + 0.001, 2, 0);
            Assert.Equal(2, hit?.CellX);
            Assert.Equal((2.4375 - 0.5) / 2, hit?.T);
        }
        CheckEdge(0.5);
        Assert.True(map.TryToggleDoor(spawn));
        CheckEdge(0.5);
        map.UpdateDoors(spawn, 0.1875);
        CheckEdge(0.25);
        Assert.True(map.TryToggleDoor(spawn));
        map.UpdateDoors(spawn, 0.375);
        CheckEdge(0.75);
    }

    [Fact]
    public void LatchSlidesWithThePanel()
    {
        var (map, spawn) = Load("..D..");
        uint CenterTexel(double y)
        {
            var pixels = new uint[1];
            SoftwareRenderer.Render(map, spawn.X, y, 0, Math.PI / 2, 1, 1, pixels);
            return pixels[0];
        }
        const uint brass = 0xFFFFCC52;
        Assert.Equal(brass, CenterTexel(0.75));
        Assert.True(map.TryToggleDoor(spawn));
        map.UpdateDoors(spawn, 0.75 / 8);
        Assert.Equal(brass, CenterTexel(0.875));
        Assert.NotEqual(brass, CenterTexel(0.75));
    }

    [Fact]
    public void CirclePassesPartiallyOpenDoorOnlyWhenItFits()
    {
        var (map, spawn) = Load("..D..");
        var player = spawn with { Y = 0.25 };
        Assert.True(map.TryToggleDoor(player));
        map.UpdateDoors(player, 0.3); // Gap 0.4, disk extends to 0.45.
        Assert.InRange(PlayerMovement.Update(map, player, Forward, 1).X, 2, 2.4375);
        map.UpdateDoors(player, 0.075); // Gap 0.5.
        Assert.Equal(3.5, PlayerMovement.Update(map, player, Forward, 1).X, 10);
    }

    [Fact]
    public void ObstructedClosingReversesBeforeSweepingThroughPlayer()
    {
        var (map, spawn) = Load("..D..");
        Assert.True(map.TryToggleDoor(spawn));
        map.UpdateDoors(spawn, 0.5625);
        var player = new PlayerState(2.5, 0.4, 0);
        Assert.True(map.TryToggleDoor(player));
        map.UpdateDoors(player, 5);
        Assert.Null(map.CastRay(player.X, player.Y, 1, 0));
        map.UpdateDoors(player, 0.75);
        Assert.Null(map.CastRay(0.5, 0.99, 1, 0));
    }

    [Fact]
    public void HorizontalPanelSlidesEastAndCanBeHitFromInsideTheCell()
    {
        var (map, _) = Load("...", "BDB", "...");
        var player = new PlayerState(1.5, 0.5, Math.PI / 2);
        Assert.True(map.TryToggleDoor(player));
        map.UpdateDoors(player, 0.375);
        Assert.Null(map.CastRay(1.25, 0.5, 0, 1));
        Assert.Equal(0.9375, map.CastRay(1.75, 0.5, 0, 1)?.T);
        var edge = map.CastRay(1.25, 1.5, 1, 0);
        Assert.Equal(0.25, edge?.T);
        Assert.Equal(WallSide.Vertical, edge?.Side);
    }

    [Fact]
    public void ClosedRelayDoorSpansThePassageBetweenMetalWalls()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "relay.json"));
        var (map, _) = LevelLoader.Load(stream, Wall, Wall);
        foreach (double y in new[] { 3.001, 3.5, 3.999 })
            Assert.Equal(0.9375, map.CastRay(5.5, y, 1, 0)?.T);
    }

    [Fact]
    public void OpenDoorTakesPrecedenceOverClosedDoorBehindIt()
    {
        var (map, spawn) = Load(".DD.");
        Assert.True(map.TryToggleDoor(spawn));
        map.UpdateDoors(spawn, 0.75);
        Assert.Equal(2, map.CastRay(spawn.X, spawn.Y, 1, 0)?.CellX);
        Assert.True(map.TryToggleDoor(spawn));
        map.UpdateDoors(spawn, 0.75);
        Assert.Equal(1, map.CastRay(spawn.X, spawn.Y, 1, 0)?.CellX);
    }
}
