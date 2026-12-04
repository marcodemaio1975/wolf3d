using System;
using System.IO;
using System.Text.Json;
using RetroRaycaster.Core;
using RetroRaycaster.Desktop;
using static Program;

internal static class Checkpoints
{
    public static void Run(string directory)
    {
        CampaignSession Session(params string[] levels)
        {
            using var manifest = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new { levels }));
            return new CampaignSession(Campaign.ReadManifest(manifest), directory);
        }

        var path = Path.Combine(directory, "checkpoint.json");
        File.Delete(path);
        var game = Session("demo.json", "relay.json", "missing.json");
        Check(game.ResumeLevel == 1, "Missing checkpoint offered a continuation.");
        game.Start(false);
        Check(!File.Exists(path), "Starting the first level wrote a checkpoint.");
        game.Advance();
        var previous = File.ReadAllText(path);
        ExpectLoadFailure(() => game.Advance());
        Check(game.Campaign.LevelNumber == 2 && File.ReadAllText(path) == previous,
            "A failed advance lost the reached level.");

        var missingFirst = Session("missing.json", "relay.json");
        ExpectLoadFailure(() => missingFirst.Start(false));
        Check(File.ReadAllText(path) == previous, "Failed new campaign erased the checkpoint.");

        var reordered = Session("demo.json", "exit.json", "relay.json", "alarm.json");
        using (var form = Open(reordered, resume: true))
            WaitForHud(form, "Livello 3/4   Energia: 0/3");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var next = reordered.Advance();
            Check(next.Map.Outcome == LevelOutcome.InProgress && reordered.Warning != null,
                "A failed save should allow play and report a warning.");
        }
        Check(File.ReadAllText(path) == previous && Directory.GetFiles(directory).Length == 1,
            "A failed replacement damaged the checkpoint or left a temporary file.");

        // Continue at the penultimate level, then reach the final exit at its spawn.
        var ending = Session("demo.json", "relay.json", "exit.json");
        ending.Start(true);
        ending.Advance();
        using (var form = Open(Session("demo.json", "relay.json", "exit.json"), resume: true))
            WaitForHud(form, "Campagna completata");
        Check(!File.Exists(path), "Campaign completion left a checkpoint.");

        File.WriteAllText(path, previous);
        using (var form = Open(Session("demo.json", "relay.json")))
            WaitForHud(form, "Livello 1/2");
        Check(!File.Exists(path), "New campaign left a checkpoint.");
        Console.WriteLine("Campaign checkpoint checks passed.");
    }

    private static void ExpectLoadFailure(Action load)
    {
        try { load(); }
        catch (IOException) { return; }
        throw new InvalidOperationException("The missing level unexpectedly loaded.");
    }
}
