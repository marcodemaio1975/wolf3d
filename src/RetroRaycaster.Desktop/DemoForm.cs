using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RetroRaycaster.Core;

namespace RetroRaycaster.Desktop;

internal sealed class DemoForm : Form
{
    private const int FrameWidth = 320;
    private const int FrameHeight = 200;
    private const double HorizontalFov = 70 * Math.PI / 180;
    private readonly Campaign campaign;
    private readonly CampaignSession session;
    private GridMap map = null!; // Assigned by LoadLevel before the simulation starts.
    private PlayerState player;
    private readonly HashSet<Keys> pressed = new();
    private readonly Timer timer = new() { Interval = 16 };
    private readonly Stopwatch clock = new();
    private bool paused;

    // GDI+ reads the Core's packed ARGB pixels directly from this stable address.
    private readonly uint[] pixels = GC.AllocateArray<uint>(FrameWidth * FrameHeight, pinned: true);
    private readonly Bitmap frame;
    private readonly double[] wallDepths = new double[FrameWidth];
    private readonly Label energyIndicator = new()
    {
        AutoSize = true, ForeColor = Color.White, BackColor = Color.Black,
        Location = new Point(8, 8), Padding = new Padding(4, 2, 4, 2)
    };

    public DemoForm(CampaignSession session, bool resume)
    {
        this.session = session;
        campaign = session.Campaign;
        frame = new Bitmap(FrameWidth, FrameHeight, FrameWidth * sizeof(uint),
            PixelFormat.Format32bppArgb, Marshal.UnsafeAddrOfPinnedArrayElement(pixels, 0));
        Text = "RetroRaycaster";
        ClientSize = new Size(FrameWidth * 3, FrameHeight * 3);
        BackColor = Color.Black;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Controls.Add(energyIndicator);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.P)
                SetPaused(!paused);
            else if (!paused && pressed.Add(e.KeyCode))
            {
                if (map.Outcome != LevelOutcome.InProgress && e.KeyCode == Keys.R)
                    LoadLevel(session.Restart);
                else if (map.IsCompleted && e.KeyCode == Keys.Enter)
                    LoadLevel(session.Advance);
                else if (map.Outcome == LevelOutcome.InProgress && e.KeyCode == Keys.E)
                    map.TryToggleDoor(player);
            }
        };
        KeyUp += (_, e) => pressed.Remove(e.KeyCode);
        Deactivate += (_, _) =>
        {
            pressed.Clear();
            SetPaused(true);
        };
        timer.Tick += (_, _) =>
        {
            if (!timer.Enabled) return;
            double dt = Math.Min(clock.Elapsed.TotalSeconds, 0.05);
            clock.Restart();
            var input = new MovementInput(Axis(Keys.W, Keys.S), Axis(Keys.D, Keys.A),
                Axis(Keys.Right, Keys.Left));
            int previousCells = map.CollectedEnergyCells;
            double previousExposure = map.ExposureSeconds;
            player = map.Tick(player, input, dt);
            if (map.Outcome != LevelOutcome.InProgress)
            {
                timer.Stop();
                clock.Reset();
                if (map.IsCompleted && campaign.IsLastLevel) session.ClearCheckpoint();
            }
            if (previousCells != map.CollectedEnergyCells || previousExposure != map.ExposureSeconds ||
                map.Outcome != LevelOutcome.InProgress) UpdateHud();
            RenderFrame();
        };
        Load += (_, _) => LoadLevel(() => session.Start(resume));
    }

    protected override void WndProc(ref Message m)
    {
        // A held key must not become a fresh press after a pause, focus or level change.
        const int keyDown = 0x0100;
        if (m.Msg == keyDown && (m.LParam.ToInt64() & (1L << 30)) != 0) return;
        base.WndProc(ref m);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Enter or Keys.Escape || base.IsInputKey(keyData);

    private int Axis(Keys positive, Keys negative) =>
        (pressed.Contains(positive) ? 1 : 0) - (pressed.Contains(negative) ? 1 : 0);

    private void SetPaused(bool value)
    {
        if (map?.Outcome != LevelOutcome.InProgress || paused == value) return;
        paused = value;
        pressed.Clear();
        if (paused)
        {
            timer.Stop();
            clock.Reset();
        }
        else
        {
            clock.Restart();
            timer.Start();
        }
        UpdateHud();
    }

    private void RenderFrame()
    {
        SoftwareRenderer.Render(map, player.X, player.Y, player.Angle, HorizontalFov,
            FrameWidth, FrameHeight, pixels, wallDepths);
        Invalidate();
    }

    private void UpdateHud()
    {
        string hud = $"Livello {campaign.LevelNumber}/{campaign.LevelCount}";
        if (map.TotalEnergyCells > 0) hud += $"   Energia: {map.CollectedEnergyCells}/{map.TotalEnergyCells}";
        if (map.IsCompleted)
        {
            hud += Environment.NewLine + (campaign.IsLastLevel
                ? "Campagna completata   Invio per ricominciare"
                : "Livello completato   Invio per il livello successivo");
            hud += " · R per rigiocare · Esc per uscire";
        }
        else if (map.Outcome == LevelOutcome.AlarmTriggered)
            hud += Environment.NewLine + "Allarme scattato — R per riprovare, Esc per uscire";
        else if (paused)
            hud += Environment.NewLine + "Pausa — P per riprendere";
        else
        {
            if (map.IsExitActive) hud += Environment.NewLine + "Uscita attiva";
            if (map.ExposureSeconds > 0)
            {
                int percent = (int)(100 * map.ExposureSeconds / GridMap.AlarmThresholdSeconds);
                hud += Environment.NewLine + $"Allerta {percent}%";
            }
        }
        if (session.Warning != null) hud += Environment.NewLine + session.Warning;
        energyIndicator.Text = hud;
    }

    private void LoadLevel(Func<(GridMap Map, PlayerState Spawn)> load)
    {
        try
        {
            (map, player) = load();
        }
        catch (IOException ex)
        {
            MessageBox.Show(this, ex.Message, "RetroRaycaster", MessageBoxButtons.OK, MessageBoxIcon.Error);
            if (campaign.LevelNumber == 0) Close();
            return;
        }
        pressed.Clear();
        UpdateHud();
        RenderFrame();
        clock.Restart();
        timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var size = ClientSize;
        float scale = Math.Min((float)size.Width / FrameWidth, (float)size.Height / FrameHeight);
        if (scale <= 0) return;
        float width = FrameWidth * scale;
        float height = FrameHeight * scale;
        var area = new RectangleF((size.Width - width) / 2, (size.Height - height) / 2, width, height);
        e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        e.Graphics.DrawImage(frame, area, new RectangleF(0, 0, FrameWidth, FrameHeight), GraphicsUnit.Pixel);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            frame.Dispose();
            GC.KeepAlive(pixels);
        }
        base.Dispose(disposing);
    }
}
