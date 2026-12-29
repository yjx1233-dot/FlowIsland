using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Island
{
    internal sealed partial class Host
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PetRect { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out PetRect rect);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);

        // Sample our own visual, then hit-test an opaque pixel without moving the mouse.
        static bool ClickThroughPet(IntPtr hwnd, PetRect rect)
        {
            var layer = HwndSource.FromHwnd(hwnd);
            double dpi = layer.CompositionTarget.TransformToDevice.M11 * 96;
            int w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
            var bitmap = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(layer.RootVisual);
            var pixels = new byte[4 * w * h];
            bitmap.CopyPixels(pixels, 4 * w, 0);
            for (int i = 0; i < w * h; ++i)
                if (pixels[i * 4 + 3] > 180)
                    return WindowFromPoint(new System.Drawing.Point(rect.Left + i % w, rect.Top + i / w)) != hwnd;
            return false;
        }

        static Forms.ToolStripMenuItem PetEntry(Forms.ToolStripItemCollection items, string title)
        {
            foreach (Forms.ToolStripItem item in items)
                if (item.Text == title) return (Forms.ToolStripMenuItem)item;
            throw new Exception("Missing pet setting " + title);
        }

        void CheckPetOptions(IntPtr hwnd)
        {
            using (var menu = new Forms.ContextMenuStrip())
            {
                AddPetMenu(menu.Items);
                var options = PetEntry(menu.Items, "萌宠设置").DropDownItems;
                Check(PetEntry(options, "双人").Checked && !PetEntry(options, "单人").Checked &&
                    PetEntry(options, "全屏自动隐藏").Checked && !PetEntry(options, "低功耗模式").Checked,
                    "pet menu defaults to duo, hide during fullscreen, normal power");
                foreach (var title in new[] { "大小", "移动速度", "动作频率" })
                {
                    var levels = PetEntry(options, title).DropDownItems;
                    Check(levels.Count == 5 && PetEntry(levels, "100%").Checked, title + " defaults to 100%");
                }
                PetEntry(options, "单人").PerformClick();
                PetEntry(PetEntry(options, "大小").DropDownItems, "140%").PerformClick();
                PetEntry(PetEntry(options, "移动速度").DropDownItems, "60%").PerformClick();
                PetEntry(PetEntry(options, "动作频率").DropDownItems, "120%").PerformClick();
                PetEntry(options, "低功耗模式").PerformClick();
            }
            var saved = Preferences.Load();
            Check(saved.PetSolo && saved.PetSize == 140 && saved.PetSpeed == 60 && saved.PetFrequency == 120 &&
                saved.PetEco && pets.Handle == hwnd && Math.Abs(pets.Interval.TotalMilliseconds - 1000.0/12) < 1,
                "solo, scale, speed, frequency and 12 fps persist without recreating the layer");
            using (var menu = new Forms.ContextMenuStrip())
            {
                AddPetMenu(menu.Items);
                var options = PetEntry(menu.Items, "萌宠设置").DropDownItems;
                Check(menu.Items.Count == 2 && PetEntry(options, "单人").Checked && !PetEntry(options, "双人").Checked &&
                    PetEntry(PetEntry(options, "大小").DropDownItems, "140%").Checked,
                    "solo hides duel action and restores size checkmark");
                PetEntry(options, "双人").PerformClick();
                PetEntry(options, "低功耗模式").PerformClick();
                foreach (var title in new[] { "大小", "移动速度", "动作频率" })
                    PetEntry(PetEntry(options, title).DropDownItems, "100%").PerformClick();
            }
            Check(!Preferences.Load().PetSolo && Math.Abs(pets.Interval.TotalMilliseconds - 1000.0/30) < 1,
                "duo restores normal frame rate");
            int originalTheme = prefs.Theme;
            foreach (int theme in new[] { 0, 1, 2, originalTheme })
                Change(() => prefs.Theme = theme);
            Check(pets.Handle == hwnd && pets.Running, "theme changes keep current pet layer");
        }

        void CheckPetLayer()
        {
            // Tests.exe uses its own temporary settings directory.
            var original = Preferences.Load();
            Check(!original.Pets && original.PetId == PetCatalog.DefaultId && pets == null &&
                !original.PetSolo && !original.PetEco && original.PetAvoidFullscreen &&
                original.PetSize == 100 && original.PetSpeed == 100 && original.PetFrequency == 100,
                "legacy preferences leave pets disabled without a timer or a window");
            new Preferences { PetSize = -100, PetSpeed = 150, PetFrequency = 84, Theme = 2 }.Save();
            var recovered = Preferences.Load();
            Check(recovered.PetSize == 100 && recovered.PetSpeed == 100 && recovered.PetFrequency == 100 &&
                recovered.Theme == 2, "invalid pet percentages recover without losing unrelated preferences");
            original.Save();
            var realProbe = detectFullscreen;
            bool simulated = false;
            detectFullscreen = _ => simulated;
            using (var menu = new Forms.ContextMenuStrip())
            {
                AddPetMenu(menu.Items);
                Check(menu.Items.Count == 2 && menu.Items[0].Text == "萌宠" && menu.Items[1].Text == "萌宠设置" &&
                    !((Forms.ToolStripMenuItem)menu.Items[0]).Checked, "pet menu defaults off");
                menu.Items[0].PerformClick();
            }
            Pump(170);
            var saved = Preferences.Load();
            Check(saved.Pets && saved.PetId == prefs.PetId && pets != null && pets.Running,
                "pet enabled and persisted");
            IntPtr hwnd = pets.Handle;
            long style = GetWindowLongPtr(hwnd, -20).ToInt64();
            Check(IsWindowVisible(hwnd) && (style & 0x080800a0) == 0x080800a0,
                "pet overlay is layered, click-through, no-activate and tool window");
            var work = displays.Target.Work;
            PetRect rect;
            Check(GetWindowRect(hwnd, out rect) && rect.Top == work.Top &&
                rect.Bottom > shell.PointToScreen(new Point(0,shell.ActualHeight)).Y,
                "top pet frame extends down into the work area");
            Check(ClickThroughPet(hwnd, rect), "rendered pet is click-through");
            CheckPetOptions(hwnd);
            simulated = true;
            Tick();
            Check(window.IsVisible && !pets.Running && !IsWindowVisible(hwnd),
                "pet fullscreen setting hides only the overlay");
            using (var menu = new Forms.ContextMenuStrip())
            {
                AddPetMenu(menu.Items);
                var options = PetEntry(menu.Items, "萌宠设置").DropDownItems;
                PetEntry(options, "全屏自动隐藏").PerformClick();
                Check(!Preferences.Load().PetAvoidFullscreen && window.IsVisible && pets.Running,
                    "pet fullscreen opt-out persists");
                prefs.AvoidFullscreen = true;
                Tick();
                Check(!window.IsVisible && !pets.Running, "island fullscreen setting always hides both");
                prefs.AvoidFullscreen = false;
                simulated = false;
                PetEntry(options, "全屏自动隐藏").PerformClick();
            }
            prefs.FloatY = 1;
            SetPosition(Preferences.Floating);
            Tick();
            Pump(130);
            Check(GetWindowRect(hwnd, out rect) && rect.Bottom == work.Bottom &&
                rect.Top < shell.PointToScreen(new Point()).Y,
                "pet frame follows floating island to bottom");
            prefs.FloatY = 0;
            SetPosition(0);
            Navigate(PanelMode.Home);
            Check(!pets.Running && !IsWindowVisible(hwnd), "expanded panel parks pets");
            using (var menu = new Forms.ContextMenuStrip())
            {
                AddPetMenu(menu.Items);
                Check(((Forms.ToolStripMenuItem)menu.Items[0]).Checked && menu.Items[2].Text == "来场对打",
                    "pet menu exposes the duel action");
                PetEntry(menu.Items, "来场对打").PerformClick();
            }
            Pump(320);
            Check(panel == PanelMode.Mini && pets.Running && IsWindowVisible(hwnd),
                "duel restores the compact island");
            HideOrRestore();
            Check(!pets.Running && !IsWindowVisible(hwnd), "hiding the island parks pets");
            HideOrRestore();
            Switch(Scene.Fullscreen);
            Check(!pets.Running && !IsWindowVisible(hwnd), "simulated fullscreen parks pets");
            Switch(Scene.Pair);
            Pump(360);
            Check(pets.Running && IsWindowVisible(hwnd) && GetWindowRect(hwnd, out rect) &&
                rect.Right <= satellite.PointToScreen(new Point()).X + 1, "pets clear task satellite");
            using (var menu = new Forms.ContextMenuStrip())
            {
                AddPetMenu(menu.Items);
                menu.Items[0].PerformClick();
            }
            Check(!Preferences.Load().Pets && pets == null && !IsWindow(hwnd),
                "disabling pets persists and releases overlay");
            detectFullscreen = realProbe;
            Switch(Scene.Idle);
            Pump(290);
        }
    }
}
