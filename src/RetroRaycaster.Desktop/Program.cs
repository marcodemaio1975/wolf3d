using System;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using RetroRaycaster.Core;

namespace RetroRaycaster.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var campaign = ReadFile("campaign.json", Campaign.ReadManifest);
            var session = new CampaignSession(campaign, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RetroRaycaster"));
            bool resume = false;
            if (session.ResumeLevel > 1)
            {
                var proceed = new TaskDialogButton("Continua");
                var restart = new TaskDialogButton("Nuova campagna");
                var page = new TaskDialogPage
                {
                    Caption = "RetroRaycaster", Heading = "Checkpoint di campagna",
                    Text = $"Continua dal livello {session.ResumeLevel}/{campaign.LevelCount} ({campaign.Filename(session.ResumeLevel)}) " +
                        $"oppure inizia dal primo livello ({campaign.Filename(1)}).",
                    Buttons = { proceed, restart }, DefaultButton = proceed, AllowCancel = true
                };
                var choice = TaskDialog.ShowDialog(page);
                if (choice != proceed && choice != restart) return;
                resume = choice == proceed;
            }
            Application.Run(new DemoForm(session, resume));
        }
        catch (IOException ex)
        {
            MessageBox.Show(ex.Message, "RetroRaycaster", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal static (GridMap Map, PlayerState Spawn) LoadLevel(string filename) =>
        ReadFile(filename, file => LevelLoader.Load(file, DemoTextures.Brick, DemoTextures.Metal));

    private static T ReadFile<T>(string filename, Func<Stream, T> read)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Levels", filename);
        try
        {
            using var file = File.OpenRead(path);
            return read(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            throw new IOException($"Could not load {path}\n\n{ex.Message}", ex);
        }
    }
}
