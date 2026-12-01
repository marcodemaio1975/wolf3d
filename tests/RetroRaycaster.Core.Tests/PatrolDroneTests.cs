using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace RetroRaycaster.Core.Tests;

public class PatrolDroneTests
{
    private static readonly WallTexture Wall = new(new uint[,] { { 0xFF553322 } });
    private static object Drone(double x, double y, double endX, double endY) =>
        new { type = "patrolDrone", x, y, endX, endY };

    private static GridMap Load(string[] rows, params object[] objects)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new { rows, objects, spawn = new { x = 0.5, y = 0.5, angleDegrees = 0 } });
        using var stream = new MemoryStream(data);
        return LevelLoader.Load(stream, Wall, Wall).Map;
    }

    [Theory]
    [InlineData("....", 0.5, 0.5, 2.5, 1.5, "horizontal or vertical")]
    [InlineData("....", 1.5, 0.5, 1.5, 0.5, "distinct")]
    [InlineData("....", -0.5, 0.5, 1.5, 0.5, "outside the map")]
    [InlineData("....", 1.5, 0.5, 4.5, 0.5, "outside the map")]
    [InlineData("....", 0.25, 0.5, 2.5, 0.5, "cell centers")]
    [InlineData("....", 0.5, 0.5, 2.75, 0.5, "cell centers")]
    [InlineData(".B..", 1.5, 0.5, 3.5, 0.5, "blocked at cell (1, 0)")]
    [InlineData(".D..", 3.5, 0.5, 0.5, 0.5, "blocked at cell (1, 0)")]
    [InlineData("...M", 0.5, 0.5, 3.5, 0.5, "blocked at cell (3, 0)")]
    public void ReportsInvalidRoute(string row, double x, double y, double endX, double endY, string reason)
    {
        var error = Assert.Throws<JsonException>(() => Load([row, "...."], Drone(x, y, endX, endY)));
        Assert.Contains("patrolDrone at objects[0]", error.Message);
        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public void RequiresBothEndCoordinates()
    {
        var error = Assert.Throws<JsonException>(() =>
            Load(["..."], new { type = "patrolDrone", x = 0.5, y = 0.5, endX = 1.5 }));
        Assert.Contains("endX and endY", error.Message);
    }

    [Theory]
    [InlineData(2, 0.5)]
    [InlineData(2.25, 0.75)]
    [InlineData(4, 2.5)]
    [InlineData(13.5, 1)]
    public void VerticalPatrolReflectsAtEitherEnd(double seconds, double expectedY)
    {
        var map = Load([".", ".", "."], Drone(0.5, 2.5, 0.5, 0.5));
        map.UpdateDrones(seconds);
        var sprite = map.Objects[0];
        Assert.Equal((0.5, expectedY), (sprite.X, sprite.Y));
    }

    [Fact]
    public void LongAndShortFramesAgreeAfterMultipleTurns()
    {
        GridMap Create() => Load(["....."], Drone(0.5, 0.5, 4.5, 0.5));
        var single = Create();
        var split = Create();
        single.UpdateDrones(29.7);
        for (int i = 0; i < 297; i++) split.UpdateDrones(0.1);
        Assert.Equal(2.8, single.Objects[0].X, 10);
        Assert.Equal(single.Objects[0].X, split.Objects[0].X, 10);
        single.UpdateDrones(0.25);
        split.UpdateDrones(0.25);
        Assert.Equal(single.Objects[0].X, split.Objects[0].X, 10);
    }

    [Theory]
    [InlineData(0.5, true)]     // Exactly six cells behind the drone.
    [InlineData(0.499, false)]
    [InlineData(6.5, true)]     // Coincident centers.
    public void DetectionIncludesRangeBoundaryAndCoincidentCenters(double playerX, bool detected)
    {
        var map = Load(["........"], Drone(6.5, 0.5, 7.5, 0.5));
        map.UpdateDrones(new PlayerState(playerX, 0.5, 0), 0.25);
        Assert.Equal(detected, map.Objects[0].IsAlert);
        Assert.Equal(detected ? 6.5 : 6.75, map.Objects[0].X);
    }

    [Theory]
    [InlineData("...B..", false)]
    [InlineData(".....B", true)]
    public void OnlyWallsBeforePlayerBlockSensor(string row, bool detected)
    {
        var map = Load([row], Drone(0.5, 0.5, 1.5, 0.5));
        map.UpdateDrones(new PlayerState(4.5, 0.5, Math.PI), 0.5);
        Assert.Equal(detected, map.Objects[0].IsAlert);
    }

    [Fact]
    public void HalfOpenDoorBlocksOnlySightLinesThroughPanel()
    {
        var map = Load(["..D.."], Drone(0.5, 0.5, 1.5, 0.5));
        var player = new PlayerState(3.5, 0.3, Math.PI);
        Assert.True(map.TryToggleDoor(player));
        map.UpdateDoors(player, 0.375);
        map.UpdateDrones(player, 0.1);
        Assert.True(map.Objects[0].IsAlert);
        map.UpdateDrones(player with { Y = 0.7 }, 0.1);
        Assert.False(map.Objects[0].IsAlert);
    }

    [Fact]
    public void AlertHoldsReturnPhaseAndDronesStayIndependentAfterPickup()
    {
        var map = Load([".............."], new { type = "energyCell", x = 2.5, y = 0.5 },
            Drone(0.5, 0.5, 4.5, 0.5), Drone(10.5, 0.5, 13.5, 0.5));
        var near = new PlayerState(2.5, 0.5, 0);
        map.UpdateDrones(new PlayerState(12.5, 0.5, 0), 5); // First drone is returning from x = 4.5.
        Assert.Equal(3.5, map.Objects[1].X);
        map.UpdateDrones(near, 0.5);
        Assert.True(map.CollectEnergyCells(near));
        for (int tick = 0; tick < 3; tick++)
        {
            map.UpdateDrones(near, 0.5);
            Assert.True(map.Objects[0].IsAlert);
            Assert.Equal(3.5, map.Objects[0].X);
            Assert.False(map.Objects[1].IsAlert);
            Assert.Equal(11.5 + tick * 0.5, map.Objects[1].X);
        }
        map.UpdateDrones(new PlayerState(12.5, 0.5, 0), 0.25);
        Assert.False(map.Objects[0].IsAlert);
        Assert.Equal(3.25, map.Objects[0].X);
        Assert.True(map.Objects[1].IsAlert);
        Assert.Equal(12.5, map.Objects[1].X);
    }

    [Fact]
    public void LosingAllContactRestartsExposureFromZero()
    {
        var map = Load([".........."], Drone(0.5, 0.5, 1.5, 0.5));
        var near = new PlayerState(1.5, 0.5, 0);
        map.Tick(near, default, 2.75);
        Assert.Equal(2.75, map.ExposureSeconds);
        map.Tick(near with { X = 9.5 }, default, 0.25);
        Assert.Equal(0, map.ExposureSeconds);
        map.Tick(near, default, 0.5);
        Assert.Equal(0.5, map.ExposureSeconds);
        Assert.Equal(LevelOutcome.InProgress, map.Outcome);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    public void ContinuousContactFailsAtOrBeyondThreshold(double lastTick)
    {
        var map = Load(["...."], Drone(0.5, 0.5, 1.5, 0.5),
            new { type = "levelExit", x = 3.5, y = 0.5 });
        var player = new PlayerState(0.5, 0.5, 0);
        map.Tick(player, default, 2);
        Assert.Equal(LevelOutcome.InProgress, map.Outcome);
        map.Tick(player, default, lastTick);
        Assert.Equal(3, map.ExposureSeconds);
        Assert.Equal(LevelOutcome.AlarmTriggered, map.Outcome);
        Assert.False(map.TryCompleteLevel(player with { X = 3.5 }));
        Assert.Equal(player, map.Tick(player, new MovementInput(1, 0, 0), 1));
        Assert.Equal(LevelOutcome.AlarmTriggered, map.Outcome);
    }

    [Fact]
    public void SixtiethFractionalTickTriggersAlarm()
    {
        var map = Load([".."], Drone(0.5, 0.5, 1.5, 0.5));
        var player = new PlayerState(0.5, 0.5, 0);
        for (int i = 0; i < 59; i++) map.Tick(player, default, 0.05);
        Assert.Equal(2.95, map.ExposureSeconds, 12);
        Assert.Equal(LevelOutcome.InProgress, map.Outcome);
        map.Tick(player, default, 0.05);
        Assert.Equal(LevelOutcome.AlarmTriggered, map.Outcome);
    }

    [Fact]
    public void OverlappingSensorsAndHandoffShareOneExposureClock()
    {
        var map = Load(["............"], Drone(0.5, 0.5, 1.5, 0.5), Drone(10.5, 0.5, 11.5, 0.5));
        var player = new PlayerState(0.5, 0.5, 0);
        map.Tick(player, default, 1);
        map.Tick(player with { X = 5.5 }, default, 1);
        Assert.True(map.Objects[0].IsAlert && map.Objects[1].IsAlert);
        Assert.Equal(2, map.ExposureSeconds);
        map.Tick(player with { X = 11.5 }, default, 1);
        Assert.False(map.Objects[0].IsAlert);
        Assert.True(map.Objects[1].IsAlert);
        Assert.Equal(LevelOutcome.AlarmTriggered, map.Outcome);
    }

    [Fact]
    public void EnteringExitAndCollectingLastCellAtThresholdCompletesLevel()
    {
        var map = Load(["...."], Drone(0.5, 0.5, 1.5, 0.5),
            new { type = "energyCell", x = 2.5, y = 0.5 }, new { type = "levelExit", x = 2.5, y = 0.5 });
        var player = new PlayerState(1.5, 0.5, 0);
        map.Tick(player, default, 2.75);
        player = map.Tick(player, new MovementInput(1, 0, 0), 0.25);
        Assert.True(map.IsExitActive);
        Assert.Equal(3, map.ExposureSeconds);
        Assert.Equal(LevelOutcome.Completed, map.Outcome);
        map.Tick(player, default, 1);
        Assert.Equal(LevelOutcome.Completed, map.Outcome);
    }

    [Fact]
    public void AlertBeaconAndRotorStripesRenderAtSensorRange()
    {
        var map = Load(["........"], Drone(6.5, 0.5, 7.5, 0.5));
        var player = new PlayerState(0.5, 0.5, 0);
        var pixels = new uint[320 * 200];
        void Render() => SoftwareRenderer.Render(map, player.X, player.Y, 0, 70 * Math.PI / 180, 320, 200, pixels);
        Render();
        Assert.DoesNotContain(0xFFFF334Au, pixels);
        Assert.DoesNotContain(0xFF252832u, pixels);
        map.UpdateDrones(player, 1);
        Render();
        Assert.Contains(0xFFFF334Au, pixels);
        Assert.Contains(0xFF252832u, pixels);
    }

    private static bool LensVisible(GridMap map, PlayerState camera)
    {
        var pixels = new uint[320 * 200];
        SoftwareRenderer.Render(map, camera.X, camera.Y, camera.Angle, 70 * Math.PI / 180, 320, 200, pixels);
        return pixels.Contains(0xFF65EAFFu);
    }

    [Fact]
    public void CollectingCellPreservesMovingSpriteAndPlayerCanCrossIt()
    {
        var map = Load(["......"], new { type = "energyCell", x = 2.5, y = 0.5 },
            Drone(1.5, 0.5, 4.5, 0.5), new { type = "levelExit", x = 5.5, y = 0.5 });
        var camera = new PlayerState(0.5, 0.5, 0);
        map.UpdateDrones(1);
        var drone = map.Objects[1];
        Assert.Equal(2.5, drone.X);
        var player = PlayerMovement.Update(map, camera, new MovementInput(1, 0, 0), 2.0 / 3);
        Assert.Equal(drone.X, player.X, 10);
        Assert.True(map.CollectEnergyCells(player));
        Assert.True(map.IsExitActive);
        Assert.Equal(drone, map.Objects[0]);
        Assert.True(LensVisible(map, camera));
        map.UpdateDrones(0.5);
        Assert.Equal(3.0, map.Objects[0].X);
        Assert.True(LensVisible(map, camera));
        Assert.True(map.TryCompleteLevel(player with { X = 5.5 }));
        map.UpdateDrones(1);
        Assert.Equal(3.0, map.Objects[0].X);
    }

    [Fact]
    public void ReloadRelayRestartsDroneBehindDoorOnOutboundLeg()
    {
        GridMap LoadRelay()
        {
            using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "relay.json"));
            return LevelLoader.Load(stream, Wall, Wall).Map;
        }
        var map = LoadRelay();
        var camera = new PlayerState(5.5, 3.5, 0);
        Assert.False(LensVisible(map, camera));
        Assert.True(map.TryToggleDoor(camera));
        map.UpdateDoors(camera, 0.75);
        Assert.True(LensVisible(map, camera));
        var start = Assert.Single(map.Objects.ToArray(), s => s.X == 7.5 && s.Y == 3.5);
        map.UpdateDrones(5);
        Assert.Contains(map.Objects.ToArray(), s => s.Texture == start.Texture && s.X == 10.5);
        var fresh = LoadRelay();
        Assert.Contains(fresh.Objects.ToArray(), s => s.Texture == start.Texture && s.X == 7.5);
        fresh.UpdateDrones(0.25);
        Assert.Contains(fresh.Objects.ToArray(), s => s.Texture == start.Texture && s.X == 7.75 && s.Y == 3.5);
    }
}
