using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Xunit;

namespace RetroRaycaster.Core.Tests;

public class CampaignTests
{
    private static Campaign Read(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return Campaign.ReadManifest(stream);
    }

    private static (GridMap Map, PlayerState Spawn) Load(string name)
    {
        double x = name switch { "relay.json" => 1.5, "demo.json" => 0.5, _ => throw new FileNotFoundException(name) };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            rows = new[] { ".." }, spawn = new { x, y = 0.5, angleDegrees = 0 },
            objects = new[] { new { type = "levelExit", x, y = 0.5 } }
        });
        using var stream = new MemoryStream(bytes);
        var texture = new WallTexture(new uint[,] { { 0xFFFFFFFF } });
        return LevelLoader.Load(stream, texture, texture);
    }

    [Fact]
    public void ManifestOrderReplayAndWrapUseFreshLevels()
    {
        var campaign = Read("""{"levels":["relay.json","demo.json"]}""");
        var first = campaign.LoadLevel(false, Load);
        Assert.Equal(1.5, first.Spawn.X);
        Assert.Equal(1, campaign.LevelNumber);
        Assert.False(campaign.IsLastLevel);
        Assert.True(first.Map.TryCompleteLevel(first.Spawn));

        var second = campaign.LoadLevel(true, Load);
        Assert.Equal(0.5, second.Spawn.X);
        Assert.True(campaign.IsLastLevel);
        Assert.True(second.Map.TryCompleteLevel(second.Spawn));
        var replay = campaign.LoadLevel(false, Load);
        Assert.Equal(2, campaign.LevelNumber);
        Assert.Equal(second.Spawn, replay.Spawn);
        Assert.False(replay.Map.IsCompleted);
        Assert.True(replay.Map.TryCompleteLevel(replay.Spawn));

        var restart = campaign.LoadLevel(true, Load);
        Assert.Equal(1, campaign.LevelNumber);
        Assert.Equal(first.Spawn, restart.Spawn);
        Assert.False(restart.Map.IsCompleted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SingleLevelCampaignRestartsItsOnlyLevel(bool advance)
    {
        var campaign = Read("""{"levels":["demo.json"]}""");
        var first = campaign.LoadLevel(false, Load);
        Assert.True(first.Map.TryCompleteLevel(first.Spawn));
        var next = campaign.LoadLevel(advance, Load);
        Assert.True(campaign.IsLastLevel);
        Assert.Equal(1, campaign.LevelNumber);
        Assert.False(next.Map.IsCompleted);
    }

    [Fact]
    public void RetryAfterAlarmReloadsRelayWithFreshState()
    {
        var campaign = Read("""{"levels":["demo.json","relay.json"]}""");
        campaign.LoadLevel(false, Load);
        (GridMap Map, PlayerState Spawn) LoadRelay(string name)
        {
            using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
            var wall = new WallTexture(new uint[,] { { 0xFFFFFFFF } });
            return LevelLoader.Load(stream, wall, wall);
        }
        var (map, spawn) = campaign.LoadLevel(true, LoadRelay);
        var player = spawn with { X = 4.5 };
        map.Tick(player, default, 0.5);
        Assert.Equal(1, map.CollectedEnergyCells);
        player = player with { X = 5.5 };
        Assert.True(map.TryToggleDoor(player));
        map.Tick(player, default, 3);
        Assert.Equal(LevelOutcome.AlarmTriggered, map.Outcome);
        Assert.Contains(map.Objects.ToArray(), s => s.IsAlert && s.X == 8);

        var replay = campaign.LoadLevel(false, LoadRelay);
        Assert.Equal(2, campaign.LevelNumber);
        Assert.Equal(spawn, replay.Spawn);
        Assert.Equal(LevelOutcome.InProgress, replay.Map.Outcome);
        Assert.Equal(0, replay.Map.ExposureSeconds);
        Assert.Equal(3, replay.Map.TotalEnergyCells);
        Assert.Equal(0, replay.Map.CollectedEnergyCells);
        replay.Map.Tick(spawn with { X = 4.5 }, default, 0);
        Assert.Equal(1, replay.Map.CollectedEnergyCells);
        Assert.False(replay.Map.IsExitActive);
        Assert.Equal(6, replay.Map.CastRay(player.X, player.Y, 1, 0)!.Value.CellX);
        Assert.Contains(replay.Map.Objects.ToArray(), s => !s.IsAlert && s.X == 7.5 && s.Y == 3.5);
        replay.Map.Tick(replay.Spawn, default, 0.25);
        Assert.Contains(replay.Map.Objects.ToArray(), s => !s.IsAlert && s.X == 7.75);
    }

    [Fact]
    public void CheckpointResolvesFilenameInCurrentManifestAndLoadsFreshLevel()
    {
        var original = Read("""{"levels":["demo.json","relay.json"]}""");
        original.LoadLevel(false, Load);
        var second = original.LoadLevel(true, Load);
        Assert.True(second.Map.TryCompleteLevel(second.Spawn));
        using var saved = new MemoryStream();
        original.WriteCheckpoint(saved);

        foreach (var (manifest, expected) in new[]
        {
            ("""{"levels":["demo.json","relay.json"]}""", 2),
            ("""{"levels":["tower.json","demo.json","relay.json"]}""", 3)
        })
        {
            saved.Position = 0;
            var current = Read(manifest);
            int target = current.ReadCheckpoint(saved);
            Assert.Equal(expected, target);
            var resumed = current.LoadLevel(target, Load);
            Assert.Equal(expected, current.LevelNumber);
            Assert.Equal(second.Spawn, resumed.Spawn);
            Assert.False(resumed.Map.IsCompleted);
        }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"version":2,"level":"relay.json"}""")]
    [InlineData("""{"version":1,"level":"removed.json"}""")]
    [InlineData("""{"version":1,"level":"demo.json"}""")]
    [InlineData("""{"version":1}""")]
    public void UnusableCheckpointStartsAtFirstLevel(string json)
    {
        var campaign = Read("""{"levels":["demo.json","relay.json"]}""");
        using var saved = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.Equal(1, campaign.ReadCheckpoint(saved));
        Assert.Equal(0, campaign.LevelNumber);
    }

    [Fact]
    public void FailedAdvanceKeepsCurrentLevelForReplay()
    {
        var campaign = Read("""{"levels":["relay.json","missing.json"]}""");
        var first = campaign.LoadLevel(false, Load);
        Assert.Throws<FileNotFoundException>(() => campaign.LoadLevel(true, Load));
        Assert.Equal(1, campaign.LevelNumber);
        Assert.Equal(first.Spawn, campaign.LoadLevel(false, Load).Spawn);
    }

    [Theory]
    [InlineData("""{"levels":[]}""")]
    [InlineData("""{"levels":[" "]}""")]
    [InlineData("{")]
    public void InvalidManifestReportsJsonError(string json) =>
        Assert.Throws<JsonException>(() => Read(json));
}
