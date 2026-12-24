using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;

namespace Island
{
    internal sealed partial class Host
    {
        // Opt-in tests only. No forced GC, working-set trimming or UI Automation.
        static void Pump(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var stop = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            stop.Tick += delegate { stop.Stop(); frame.Continue = false; };
            stop.Start();
            Dispatcher.PushFrame(frame);
        }

        static void Reading(Process p, string stage, Stopwatch elapsed, TimeSpan cpu)
        {
            p.Refresh();
            Console.WriteLine("{0} wall={1:F2}s CPU_core={2:F2}% WS={3:F2}MiB private={4:F2}MiB managed={5:F2}MiB handles={6}",
                stage, elapsed.Elapsed.TotalSeconds, (p.TotalProcessorTime - cpu).TotalSeconds * 100 / elapsed.Elapsed.TotalSeconds,
                p.WorkingSet64 / 1048576.0, p.PrivateMemorySize64 / 1048576.0, GC.GetTotalMemory(false) / 1048576.0, p.HandleCount);
        }

        internal void Benchmark()
        {
            prefs.AvoidFullscreen = false;
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            tick.Tick += delegate { Tick(); };
            using (Process p = Process.GetCurrentProcess())
            {
                Switch(Scene.Live);
                tick.Start();
                try
                {
                    var watch = Stopwatch.StartNew();
                    var cpu = p.TotalProcessorTime;
                    do { Pump(500); } while ((codex.Busy || agy.Busy) && watch.Elapsed.TotalSeconds < 32);
                    Pump(1200);
                    Reading(p,"startup",watch,cpu);
                    Console.WriteLine("motion={0} quota sources ok={1}/{2}", Motion, codex.Rows.Length>0, agy.Rows.Length>0);
                    cpu = p.TotalProcessorTime;
                    watch.Restart();
                    Pump(15000);
                    Reading(p,"idle",watch,cpu);

                    // Same visible workload on both builds. Ignore the cold first layout.
                    Navigate(PanelMode.Home);
                    Pump(550);
                    Navigate(PanelMode.Mini);
                    Pump(550);
                    var gaps = new List<double>();
                    var first = new List<double>();
                    watch.Restart();
                    cpu = p.TotalProcessorTime;
                    for (int k = 0; k < 24; ++k)
                    {
                        double last = 0, height = shell.ActualHeight;
                        var span = Stopwatch.StartNew();
                        EventHandler sample = delegate
                        {
                            double now = span.Elapsed.TotalMilliseconds;
                            if (height == shell.ActualHeight) return;
                            if (last > 0) gaps.Add(now - last); else first.Add(now);
                            last = now;
                            height = shell.ActualHeight;
                        };
                        CompositionTarget.Rendering += sample;
                        try { Navigate(k%2==0 ? PanelMode.Home : PanelMode.Mini); Pump(480); }
                        finally { CompositionTarget.Rendering -= sample; }
                    }
                    Reading(p,"transitions",watch,cpu);
                    if (gaps.Count > 0)
                    {
                        gaps.Sort(); first.Sort();
                        Console.WriteLine("resizes={0} intervals={1} p50={2:F1}ms p95={3:F1}ms max={4:F1}ms >33.3ms={5} first_p95={6:F1}ms",
                            first.Count,gaps.Count,gaps[gaps.Count/2],gaps[(int)(.95*(gaps.Count-1))],gaps[gaps.Count-1],
                            gaps.FindAll(x => x > 100.0/3).Count,first[(int)(.95*(first.Count-1))]);
                    }
                    cpu = p.TotalProcessorTime;
                    watch.Restart();
                    Pump(8000);
                    Reading(p,"settled",watch,cpu);
                }
                finally { tick.Stop(); }
            }
        }
    }
}
