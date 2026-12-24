using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Island
{
    // Read only static labels in Antigravity's open Settings dialog. No
    // clicks, key presses, browser endpoints, clipboard or credential access.
    internal static class DesktopUsage
    {
        static readonly object gate = new object();
        static Task<QuotaResult> outstanding;

        internal static QuotaResult Read()
        {
            // A hung accessibility provider should neither block the UI nor
            // cause a new thread to be created on each refresh.
            Task<QuotaResult> query;
            lock (gate)
            {
                if (outstanding == null || outstanding.IsCompleted)
                    outstanding = Task.Run(() => FindPage());
                query = outstanding;
            }
            return query.Wait(4000) ? query.Result : new QuotaResult(QuotaIssue.Timeout) { Origin = QuotaSources.Usage };
        }

        static QuotaResult FindPage()
        {
            var running = Process.GetProcessesByName("Antigravity");
            try
            {
                foreach (var process in running)
                {
                    try
                    {
                        IntPtr handle = process.MainWindowHandle;
                        if (handle == IntPtr.Zero) continue;
                        var app = AutomationElement.FromHandle(handle);
                        if (app.Current.ProcessId != process.Id) continue;
                        var settings = app.FindFirst(TreeScope.Descendants, new AndCondition(
                            new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Group),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Pane)),
                            new OrCondition(new PropertyCondition(AutomationElement.NameProperty, "Settings"),
                                new PropertyCondition(AutomationElement.NameProperty, "设置"))));
                        if (settings == null) continue;
                        var cards = settings.FindFirst(TreeScope.Descendants, new OrCondition(
                            new PropertyCondition(AutomationElement.NameProperty, "Gemini Models"),
                            new PropertyCondition(AutomationElement.NameProperty, "Gemini 模型"),
                            new PropertyCondition(AutomationElement.NameProperty, "Gemini模型"),
                            new PropertyCondition(AutomationElement.NameProperty, "Claude and GPT models"),
                            new PropertyCondition(AutomationElement.NameProperty, "Claude 和 GPT 模型")));
                        if (cards == null) continue;
                        var rows = UsageCards.Parse(Labels(settings), DateTime.UtcNow);
                        if (rows.Length != 0)
                            return new QuotaResult(rows) { Snapshot = true, Origin = QuotaSources.Usage };
                    }
                    catch (Exception) { /* The window may have closed or changed views. */ }
                }
                return new QuotaResult(running.Length == 0 ? QuotaIssue.Missing : QuotaIssue.DesktopOnly);
            }
            finally { foreach (var process in running) process.Dispose(); }
        }

        static IEnumerable<string> Labels(AutomationElement settings)
        {
            var request = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
            request.Add(AutomationElement.NameProperty);
            using (request.Activate())
            {
                var fields = settings.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                foreach (AutomationElement field in fields) yield return field.Cached.Name;
            }
        }
    }
}
