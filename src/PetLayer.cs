using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Island
{
    internal sealed partial class Host
    {
        PetLayer pets;
        bool duelRequested;

        void StartPetDuel()
        {
            duelRequested = true;
            hidden = false;
            panel = PanelMode.Mini;
            idleCached = false;
            if (scene == Scene.Fullscreen) Switch(Scene.Live);
            else Tick();
        }

        void SyncPets()
        {
            var id = PetCatalog.Resolve(prefs.PetId);
            if (pets != null && (!prefs.Pets || pets.Id != id))
            {
                pets.Dispose();
                pets = null;
            }
            if (!prefs.Pets) { duelRequested = false; return; }
            if (prefs.PetSolo || id != "spider-duo") duelRequested = false;
            if (!window.IsVisible || panel != PanelMode.Mini || wasBanner || (fullscreen && prefs.PetAvoidFullscreen))
            {
                if (pets != null) pets.Pause();
                return;
            }
            if (pets == null)
            {
                try { pets = new PetLayer(id, window, shell, satellite, displays); }
                catch (Exception e)
                {
                    if (!(e is IOException || e is InvalidDataException || e is FileFormatException ||
                        e is System.ComponentModel.Win32Exception)) throw;
                    Trace.WriteLine(e);
                    prefs.Pets = duelRequested = false;
                    prefs.Save();
                    tray.ShowBalloonTip(3000, "FlowIsland", "无法加载萌宠，已关闭萌宠显示。",
                        System.Windows.Forms.ToolTipIcon.Warning);
                    return;
                }
            }
            pets.Configure(prefs);
            if (duelRequested) { pets.Duel(); duelRequested = false; }
            pets.Resume();
        }
    }

    // A separate layered popup leaves both the island's gestures and the
    // desktop under each sprite clickable. Its owner controls the Z order.
    internal sealed class PetLayer : IDisposable
    {
        const int Popup = unchecked((int)0x80000000);
        const int NoActivate = 0x08000000, ToolWindow = 0x80, Transparent = 0x20;
        const int NoZOrder = 4, NoFocus = 16, Show = 64;
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hwnd, int command);

        internal readonly string Id;
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        readonly Stopwatch clock = new Stopwatch();
        readonly PetAnimation animation;
        readonly HwndSource source;
        readonly DrawingVisual canvas = new DrawingVisual();
        readonly Window owner;
        readonly FrameworkElement shell, satellite;
        readonly DisplayLayout displays;
        Rectangle bounds;

        internal IntPtr Handle { get { return source.Handle; } }
        internal bool Running { get { return timer.IsEnabled; } }
        internal TimeSpan Interval { get { return timer.Interval; } }

        internal PetLayer(string id, Window owner, FrameworkElement shell, FrameworkElement satellite,
            DisplayLayout displays)
        {
            Id = id;
            this.owner = owner;
            this.shell = shell;
            this.satellite = satellite;
            this.displays = displays;
            animation = new PetAnimation(id);
            var work = displays.Target.Work;
            var options = new HwndSourceParameters("FlowIsland.Pets", 1, 1)
            {
                PositionX = work.Left, PositionY = work.Top,
                WindowStyle = Popup, ExtendedWindowStyle = NoActivate | ToolWindow | Transparent,
                UsesPerPixelOpacity = true, ParentWindow = new WindowInteropHelper(owner).Handle
            };
            source = new HwndSource(options);
            source.RootVisual = canvas;
            timer.Tick += Draw;
        }

        internal void Configure(Preferences prefs)
        {
            var interval = TimeSpan.FromMilliseconds(1000.0 / (prefs.PetEco ? 12 : 30));
            if (timer.Interval != interval) timer.Interval = interval;
            animation.Configure(prefs.PetSolo, prefs.PetSize, prefs.PetSpeed, prefs.PetFrequency, prefs.PetEco);
        }

        internal void Duel() { animation.Duel(); }

        internal void Resume()
        {
            if (Running || source.IsDisposed) return;
            timer.Start();
            Draw(null, EventArgs.Empty);
        }

        void Hide()
        {
            clock.Stop();
            if (!bounds.IsEmpty && !source.IsDisposed) ShowWindow(Handle, 0);
            bounds = Rectangle.Empty;
        }

        internal void Pause()
        {
            timer.Stop();
            Hide();
        }

        void Draw(object sender, EventArgs args)
        {
            if (source.IsDisposed || !owner.IsVisible) { Pause(); return; }
            // Wait for a folding card to return to the compact strip.
            if (!shell.IsVisible || shell.ActualHeight > 50 || shell.ActualHeight < 1 || shell.ActualWidth < 1)
            {
                Hide();
                return;
            }
            var screen = displays.Target;
            var work = screen.Work;
            double scale = displays.ScaleFor(owner, screen);
            var p = shell.PointToScreen(new Point());
            var end = shell.PointToScreen(new Point(shell.ActualWidth, shell.ActualHeight));
            // A task satellite occupies the space immediately to the right.
            double rightEdge = satellite.IsVisible
                ? Math.Min(work.Right, satellite.PointToScreen(new Point()).X) : work.Right;
            var next = Rectangle.FromLTRB(
                Math.Max(work.Left, (int)Math.Floor(p.X - 80 * scale)),
                Math.Max(work.Top, (int)Math.Floor(p.Y - 120 * scale)),
                Math.Min((int)rightEdge, (int)Math.Ceiling(end.X + 80 * scale)),
                Math.Min(work.Bottom, (int)Math.Ceiling(end.Y + 120 * scale)));
            if (next.Width <= 0 || next.Height <= 0) { Hide(); return; }
            if (bounds != next)
            {
                if (!SetWindowPos(Handle, IntPtr.Zero, next.X, next.Y, next.Width, next.Height,
                    NoZOrder | NoFocus | Show)) return;
                bounds = next;
            }
            // Monitor bounds are physical pixels. Include the island's fit
            // transform and the popup's own DPI while crossing monitors.
            var transform = new Matrix(scale, 0, 0, scale, p.X - bounds.Left, p.Y - bounds.Top);
            transform.Append(source.CompositionTarget.TransformFromDevice);
            if (canvas.Transform == null || canvas.Transform.Value != transform)
                canvas.Transform = new MatrixTransform(transform);
            clock.Start();
            using (var dc = canvas.RenderOpen())
            {
                animation.Draw(dc, clock.Elapsed.TotalSeconds, shell.ActualWidth, shell.ActualHeight,
                    Math.Max(0, (p.Y - work.Top) / scale), Math.Max(0, (work.Bottom - end.Y) / scale),
                    Math.Max(0, (p.X - work.Left) / scale), Math.Max(0, (rightEdge - end.X) / scale));
            }
        }

        public void Dispose()
        {
            timer.Stop();
            timer.Tick -= Draw;
            if (!source.IsDisposed) source.Dispose();
        }
    }
}
