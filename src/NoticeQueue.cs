using System;
using System.Collections.Generic;
using System.Globalization;

namespace Island
{
    internal sealed class NoticeItem
    {
        internal readonly string Key, AppName;
        internal readonly DateTime CreatedUtc;
        internal string Title { get; private set; }
        internal string Body { get; private set; }

        internal NoticeItem(string key, string appName, string title, string body, DateTime createdUtc)
        {
            Key = key ?? "";
            AppName = String.IsNullOrWhiteSpace(appName) ? "Windows" : appName;
            Title = title ?? "";
            Body = body ?? "";
            CreatedUtc = createdUtc;
        }

        // Scrub the item itself so references held by a display also lose the text.
        internal void HideText() { Title = Body = ""; }
    }

    // Owned by the dispatcher. A late arrival joins the tail, even if its
    // creation time is older than the notice already on screen.
    internal sealed class NoticeQueue
    {
        internal const int DefaultCapacity = 20;
        internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
        static readonly NoticeItem[] Empty = new NoticeItem[0];
        readonly int capacity;
        readonly List<NoticeItem> items = new List<NoticeItem>();

        internal NoticeQueue(int capacity = DefaultCapacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException("capacity");
            this.capacity = capacity;
        }

        internal int Count { get { return items.Count; } }
        internal NoticeItem Head { get { return Count == 0 ? null : items[0]; } }

        internal bool Enqueue(NoticeItem item, bool showText = true)
        {
            if (item == null || String.IsNullOrEmpty(item.Key)) return false;
            if (!showText) item.HideText();
            foreach (var existing in items)
                if (existing.Key == item.Key) return false;
            if (Count == capacity) Pop();
            items.Add(item);
            return true;
        }

        internal NoticeItem Pop()
        {
            var first = Head;
            if (first != null) items.RemoveAt(0);
            return first;
        }

        internal void HideText()
        {
            foreach (var item in items) item.HideText();
        }

        internal void Clear()
        {
            HideText();
            items.Clear();
        }

        internal int Expire(DateTime nowUtc)
        {
            int before = Count;
            for (int i = Count - 1; i >= 0; --i)
            {
                if (nowUtc - items[i].CreatedUtc < Lifetime) continue;
                items[i].HideText();
                items.RemoveAt(i);
            }
            return before - Count;
        }

        internal NoticeItem[] Drain()
        {
            if (Count == 0) return Empty;
            var copy = items.ToArray();
            items.Clear();
            return copy;
        }
    }

    // Windows may return a whole snapshot in arbitrary order. A timestamp
    // watermark alone would skip delayed toasts and ties in subsequent polls.
    internal struct NoticeId : IComparable<NoticeId>
    {
        internal readonly DateTime CreatedUtc;
        readonly uint id;

        internal NoticeId(DateTime createdUtc, uint id)
        {
            CreatedUtc = createdUtc;
            this.id = id;
        }

        public int CompareTo(NoticeId other)
        {
            int order = CreatedUtc.CompareTo(other.CreatedUtc);
            return order == 0 ? id.CompareTo(other.id) : order;
        }

        internal string Key
        {
            get { return CreatedUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "-" + id.ToString(CultureInfo.InvariantCulture); }
        }
    }

    // Worker-only history retains identities, never toast content or COM objects.
    internal sealed class NoticeHistory
    {
        readonly SortedSet<NoticeId> seen = new SortedSet<NoticeId>();
        DateTime cutoff;

        internal NoticeHistory(DateTime enabledUtc) { cutoff = enabledUtc; }

        internal SortedList<NoticeId, T> SelectNew<T>(IEnumerable<T> snapshot,
            DateTime nowUtc, Func<T, NoticeId> identify)
        {
            var oldest = nowUtc - NoticeQueue.Lifetime;
            if (oldest > cutoff) cutoff = oldest;
            while (seen.Count > 0 && seen.Min.CreatedUtc <= cutoff) seen.Remove(seen.Min);
            var fresh = new SortedList<NoticeId, T>();
            foreach (T item in snapshot)
            {
                NoticeId id;
                try { id = identify(item); }
                catch (Exception) { continue; } // Removed during enumeration.
                if (id.CreatedUtc <= cutoff || id.CreatedUtc > nowUtc || !seen.Add(id)) continue;
                fresh.Add(id, item);
                // Don't load display metadata or text for entries that would be evicted.
                if (fresh.Count > NoticeQueue.DefaultCapacity) fresh.RemoveAt(0);
            }
            return fresh;
        }
    }
}
