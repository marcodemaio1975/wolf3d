using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using RetroRaycaster.Core;
using RetroRaycaster.Desktop;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        var directory = Directory.CreateTempSubdirectory("RetroRaycaster-");
        try
        {
            CheckPause(directory.FullName);
            Checkpoints.Run(directory.FullName);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void CheckPause(string directory)
    {
        using var manifest = new MemoryStream("""{"levels":["demo.json"]}"""u8.ToArray());
        var campaign = Campaign.ReadManifest(manifest);
        using var form = Open(new CampaignSession(campaign, directory));
        var initial = FrameHash(form);
        Down(form, Keys.W);
        Activate(form, false);
        ExpectHud(form, "Pausa — P per riprendere");
        Down(form, Keys.E);
        Activate(form, true);
        ExpectHud(form, "Pausa");
        form.ClientSize = new Size(480, 300);
        form.Refresh();
        form.ClientSize = new Size(640, 400);
        Press(form, Keys.P);
        Check(!form.Controls[0].Text.Contains("Pausa"), "P did not resume the level.");
        Down(form, Keys.W, repeat: true);
        Down(form, Keys.E, repeat: true);
        PumpFor(350);
        Check(FrameHash(form) == initial, "Movement or a door changed after focus loss.");
        Press(form, Keys.E);
        PumpFor(80);
        Down(form, Keys.P);
        var partialDoor = FrameHash(form);
        Check(partialDoor != initial, "E did not open the door during play.");
        Down(form, Keys.P, repeat: true);
        ExpectHud(form, "Pausa");
        Activate(form, false);
        Activate(form, true);
        ExpectHud(form, "Pausa");
        PumpFor(800);
        Check(FrameHash(form) == partialDoor, "The door moved during pause.");
        Press(form, Keys.Escape);
        Check(form.IsDisposed, "Esc did not close the paused form.");

        using var endings = new MemoryStream("""{"levels":["exit.json","alarm.json"]}"""u8.ToArray());
        using var final = Open(new CampaignSession(Campaign.ReadManifest(endings), directory));
        WaitForHud(final, "Livello completato");
        CheckFinalScreen(final);
        Press(final, Keys.R);
        ExpectHud(final, "Uscita attiva");
        WaitForHud(final, "Livello completato");
        Press(final, Keys.Enter);
        WaitForHud(final, "Allerta");
        string path = Path.Combine(directory, "checkpoint.json");
        var checkpoint = File.ReadAllText(path);
        string exposure = final.Controls[0].Text;
        Press(final, Keys.P);
        PumpFor(3200);
        ExpectHud(final, "Pausa");
        Press(final, Keys.P);
        Check(final.Controls[0].Text == exposure, "Exposure changed during pause.");
        WaitForHud(final, "Allarme scattato");
        CheckFinalScreen(final);
        Press(final, Keys.Enter);
        ExpectHud(final, "Allarme scattato");
        Press(final, Keys.R);
        Check(!final.Controls[0].Text.Contains("Allarme"), "R did not restart after the alarm.");
        Check(File.ReadAllText(path) == checkpoint, "Pause, alarm or retry changed the checkpoint.");
        Console.WriteLine("WinForms pause checks passed.");
    }

    internal static DemoForm Open(CampaignSession session, bool resume = false)
    {
        var form = new DemoForm(session, resume)
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-10000, -10000), ClientSize = new Size(640, 400)
        };
        form.Show();
        return form;
    }

    private static void CheckFinalScreen(Form form)
    {
        string message = form.Controls[0].Text;
        Press(form, Keys.P);
        Activate(form, false);
        Activate(form, true);
        Check(form.Controls[0].Text == message, "Terminal HUD changed.");
    }

    private static void Activate(Form form, bool active) =>
        SendMessage(form.Handle, 0x0006 /* WM_ACTIVATE */, active ? 1 : 0, 0);

    private static void Down(Form form, Keys key, bool repeat = false) =>
        SendMessage(form.Handle, 0x0100 /* WM_KEYDOWN */, (int)key, repeat ? 0x40000001 : 1);

    private static void Press(Form form, Keys key)
    {
        Down(form, key);
        if (!form.IsDisposed) SendMessage(form.Handle, 0x0101 /* WM_KEYUP */, (int)key, 0);
    }

    private static int FrameHash(Form form)
    {
        using var image = new Bitmap(form.ClientSize.Width, form.ClientSize.Height);
        form.DrawToBitmap(image, form.ClientRectangle);
        var hash = new HashCode();
        // Sample the scene below the HUD.
        for (int y = image.Height / 4; y < image.Height; y += 3)
            for (int x = 0; x < image.Width; x += 3)
                hash.Add(image.GetPixel(x, y).ToArgb());
        return hash.ToHashCode();
    }

    internal static void WaitForHud(Form form, string text)
    {
        var timeout = Stopwatch.StartNew();
        while (!form.Controls[0].Text.Contains(text) && timeout.ElapsedMilliseconds < 10000)
            PumpFor(10);
        ExpectHud(form, text);
    }

    private static void PumpFor(int milliseconds)
    {
        var elapsed = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            Thread.Sleep(1);
        } while (elapsed.ElapsedMilliseconds < milliseconds);
    }

    private static void ExpectHud(Form form, string text) =>
        Check(form.Controls[0].Text.Contains(text), $"Expected '{text}' in '{form.Controls[0].Text}'.");

    internal static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
