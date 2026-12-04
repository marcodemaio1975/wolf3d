using System;
using System.IO;
using RetroRaycaster.Core;

namespace RetroRaycaster.Desktop;

internal sealed class CampaignSession
{
    private readonly string directory;
    private readonly string path;
    public Campaign Campaign { get; }
    public int ResumeLevel { get; }
    public string? Warning { get; private set; }

    public CampaignSession(Campaign campaign, string directory)
    {
        Campaign = campaign;
        this.directory = directory;
        path = Path.Combine(directory, "checkpoint.json");
        try
        {
            using var file = File.OpenRead(path);
            ResumeLevel = campaign.ReadCheckpoint(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ResumeLevel = 1;
        }
    }

    public (GridMap Map, PlayerState Spawn) Start(bool continueCampaign)
    {
        var level = Campaign.LoadLevel(continueCampaign ? ResumeLevel : 1, Program.LoadLevel);
        if (!continueCampaign && ResumeLevel > 1) ClearCheckpoint();
        return level;
    }

    public (GridMap Map, PlayerState Spawn) Restart() => Campaign.LoadLevel(false, Program.LoadLevel);

    public (GridMap Map, PlayerState Spawn) Advance()
    {
        var level = Campaign.LoadLevel(true, Program.LoadLevel);
        if (Campaign.LevelNumber == 1) ClearCheckpoint();
        else TryUpdate(Save);
        return level;
    }

    public void ClearCheckpoint() => TryUpdate(() =>
    {
        try { File.Delete(path); }
        catch (DirectoryNotFoundException) { }
    });

    private void Save()
    {
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            {
                Campaign.WriteCheckpoint(file);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private void TryUpdate(Action update)
    {
        try
        {
            update();
            Warning = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning = "Impossibile aggiornare il checkpoint.";
        }
    }
}
