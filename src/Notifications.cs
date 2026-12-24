using System;
using System.Text;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Access = Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus;

namespace Island
{
    internal sealed class Notifications : IDisposable
    {
        static readonly NoticeItem[] Empty = new NoticeItem[0];
        readonly NoticeQueue pending = new NoticeQueue();
        NoticeItem current;
        NoticeHistory history;
        volatile bool disposed;
        volatile int previewVersion;
        bool preview = true;
        DateTime previewSince;
        bool enabled, busy;

        public Notifications() { State = "未开启"; }
        public string State { get; private set; }
        public string AppName { get { return current == null ? "" : current.AppName; } }
        public string Title { get { return current == null ? "" : current.Title; } }
        public string Body { get { return current == null ? "" : current.Body; } }
        public string Key { get { return current == null ? "" : current.Key; } }

        public NoticeItem[] Drain()
        {
            pending.Expire(DateTime.UtcNow);
            current = null;
            return pending.Drain();
        }

        public void SetPreview(bool showText)
        {
            if (disposed || preview == showText) return;
            preview = showText;
            previewVersion++;
            previewSince = DateTime.UtcNow;
            if (!showText) pending.HideText();
        }

        public void HideText() { SetPreview(false); }

        // Called only by an explicit UI action, even if Windows already reports Allowed.
        public async void Enable()
        {
            if (disposed || busy || enabled) return;
            busy = true;
            State = "等待授权";
            try
            {
                var listener = UserNotificationListener.Current;
                Access access = listener.GetAccessStatus();
                if (access != Access.Allowed)
                {
                    var request = listener.RequestAccessAsync();
                    await Completion(request);
                    if (disposed) return;
                    access = request.GetResults();
                }
                enabled = access == Access.Allowed;
                State = enabled ? "已开启" : Denial(access);
                // Ignore notifications that already existed when consent was granted.
                if (enabled) history = new NoticeHistory(DateTime.UtcNow);
            }
            catch (Exception ex) { Fail(ex); }
            finally { busy = false; }
        }

        public void Refresh() { Refresh(preview); }

        // Only the dispatcher mutates pending and the legacy latest-item view.
        public async void Refresh(bool showText)
        {
            SetPreview(showText);
            if (disposed || busy || !enabled) return;
            busy = true;
            try
            {
                int version = previewVersion;
                DateTime revealAfter = preview ? previewSince : DateTime.MaxValue;
                var batch = await Task.Run(() => ReadBatch(version, revealAfter));
                if (disposed) return;
                var now = DateTime.UtcNow;
                pending.Expire(now);
                current = null;
                foreach (var item in batch)
                {
                    if (now - item.CreatedUtc >= NoticeQueue.Lifetime) continue;
                    // Hiding then immediately showing must not resurrect in-flight text.
                    if (pending.Enqueue(item, preview && version == previewVersion)) current = item;
                }
            }
            catch (Exception ex) { Fail(ex); }
            finally { busy = false; }
        }

        static Task Completion<T>(IAsyncOperation<T> operation)
        {
            var ready = new TaskCompletionSource<bool>();
            operation.Completed = (sender, status) => ready.TrySetResult(true);
            return ready.Task;
        }

        NoticeItem[] ReadBatch(int version, DateTime revealAfter)
        {
            if (disposed) return Empty;
            var listener = UserNotificationListener.Current;
            if (listener.GetAccessStatus() != Access.Allowed) throw new UnauthorizedAccessException();
            if (disposed) return Empty;
            var request = listener.GetNotificationsAsync(NotificationKinds.Toast);
            if (!Completion(request).Wait(3000))
            {
                request.Cancel();
                throw new TimeoutException();
            }
            if (disposed) return Empty;
            if (listener.GetAccessStatus() != Access.Allowed) throw new UnauthorizedAccessException();
            var items = request.GetResults();
            var selected = history.SelectNew(items, DateTime.UtcNow,
                item => new NoticeId(item.CreationTime.UtcDateTime, item.Id));
            if (selected.Count == 0) return Empty;
            var batch = new NoticeItem[selected.Count];
            for (int i = 0; i < selected.Count; ++i)
            {
                if (disposed) return Empty;
                var id = selected.Keys[i];
                batch[i] = Extract(selected.Values[i], id, id.CreatedUtc > revealAfter && version == previewVersion);
            }
            return batch;
        }

        static NoticeItem Extract(UserNotification selected, NoticeId id, bool showText)
        {
            string app = "", title = "", content = "";
            try { app = Clean(selected.AppInfo.DisplayInfo.DisplayName); }
            catch (Exception) { /* Some desktop apps have no display metadata. */ }
            // Do not request a text binding at all in private mode.
            if (!showText) return new NoticeItem(id.Key, app, "", "", id.CreatedUtc);
            try
            {
                var binding = selected.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                if (binding != null)
                {
                    var text = binding.GetTextElements();
                    if (text.Count > 0) title = Clean(text[0].Text);
                    var body = new StringBuilder();
                    for (int i = 1; i < text.Count; ++i)
                    {
                        if (body.Length > 0) body.Append(' ');
                        body.Append(Clean(text[i].Text));
                    }
                    content = body.ToString().Trim();
                }
            }
            catch (Exception) { /* Keep the app name for toasts without readable text. */ }
            return new NoticeItem(id.Key, app, title, content, id.CreatedUtc);
        }

        static string Clean(string value)
        {
            return (value ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        static string Denial(Access access)
        {
            return access == Access.Denied ? "系统已拒绝" : "未授权";
        }

        void Fail(Exception error)
        {
            if (disposed) return;
            enabled = false;
            current = null;
            pending.Clear();
            // HRESULT_FROM_WIN32(APPMODEL_ERROR_NO_PACKAGE)
            State = error.HResult == unchecked((int)0x80073D54) ? "需要包身份" :
                    error is UnauthorizedAccessException ? "系统已拒绝" : "读取失败";
        }

        public void Dispose()
        {
            disposed = true;
            enabled = false;
            current = null;
            pending.Clear();
            State = "未开启";
        }
    }
}
