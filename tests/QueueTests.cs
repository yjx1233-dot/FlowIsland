using System;
using System.Collections.Generic;

namespace Island
{
    internal static class QueueTests
    {
        static readonly DateTime Now = new DateTime(2030, 1, 2, 12, 0, 0, DateTimeKind.Utc);

        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("FAILED notice queue: " + name);
        }

        static NoticeItem Item(string key, int age = 0)
        {
            return new NoticeItem(key, "test", "title", "body", Now.AddSeconds(-age));
        }

        static void CheckBatches()
        {
            var enabled = Now.AddSeconds(-20);
            var history = new NoticeHistory(enabled);
            var oldest = new NoticeId(Now.AddSeconds(-3), 8);
            var second = new NoticeId(Now, 2);
            var third = new NoticeId(Now, 10);
            var snapshot = new[] { third, second, oldest, second, new NoticeId(enabled, 9) };
            var batch = history.SelectNew(snapshot, Now, id => id);
            Check(batch.Count == 3 && batch.Keys[0].Key == oldest.Key &&
                batch.Keys[1].Key == second.Key && batch.Keys[2].Key == third.Key,
                "all arrivals sorted by creation time and numeric ID");
            Check(history.SelectNew(snapshot, Now, id => id).Count == 0, "repeat snapshot");

            var delayed = new NoticeId(Now.AddSeconds(-1), 10);
            var tie = new NoticeId(Now, 1);
            var later = new NoticeId(Now.AddSeconds(1), 10);
            batch = history.SelectNew(new[] { second, later, tie, delayed }, Now, id => id);
            Check(batch.Count == 2 && batch.Keys[0].Key == delayed.Key && batch.Keys[1].Key == tie.Key,
                "late arrival, reused ID and lower ID at same timestamp");
            Check(history.SelectNew(new[] { later }, Now.AddSeconds(1), id => id).Count == 1,
                "future timestamp deferred");
            Check(history.SelectNew(snapshot, Now.AddMinutes(2), id => id).Count == 0,
                "expired identities do not replay");

            var burst = new List<NoticeId>();
            for (uint i = 30; i > 0; --i) burst.Add(new NoticeId(Now, i));
            history = new NoticeHistory(enabled);
            batch = history.SelectNew(burst, Now, id => id);
            Check(batch.Count == 20 && batch.Keys[0].Key == new NoticeId(Now, 11).Key &&
                batch.Keys[19].Key == new NoticeId(Now, 30).Key, "newest twenty survive burst");
            Check(history.SelectNew(burst, Now, id => id).Count == 0, "evictions stay deduplicated");
        }

        internal static void Run()
        {
            CheckBatches();
            var queue = new NoticeQueue(2);
            Check(queue.Head == null && queue.Pop() == null && queue.Count == 0, "empty");
            Check(queue.Enqueue(Item("1")) && queue.Enqueue(Item("2")) &&
                !queue.Enqueue(Item("1")) && queue.Count == 2 && queue.Head.Key == "1", "dedup before eviction");
            queue.Enqueue(Item("3"));
            Check(queue.Count == 2 && queue.Pop().Key == "2" && queue.Head.Key == "3", "bounded FIFO");
            var held = queue.Head;
            queue.Enqueue(Item("4"));
            queue.HideText();
            var drained = queue.Drain();
            Check(drained.Length == 2 && drained[0].AppName == "test" && held.Title == "" &&
                held.Body == "" && drained[1].Title == "" && drained[1].Body == "", "hide pending and displayed text");
            Check(queue.Count == 0 && queue.Drain().Length == 0, "drain once");
            queue.Enqueue(Item("5"), false);
            queue.Enqueue(Item("6"), true);
            Check(queue.Head.Title == "" && queue.Pop().Body == "" && queue.Head.Title == "title",
                "preview affects only future items");
            held = queue.Head;
            queue.Clear();
            Check(queue.Count == 0 && held.Title == "" && held.Body == "", "clear drops retained content");

            queue.Enqueue(Item("recent", 119));
            queue.Enqueue(Item("late", 120));
            Check(queue.Expire(Now) == 1 && queue.Head.Key == "recent", "expiry scans non-head items");
            Check(queue.Expire(Now.AddSeconds(1)) == 1 && queue.Count == 0, "exact expiry boundary");
            Console.WriteLine("PASS notification batches, ordering, deduplication, capacity, privacy and expiry");
        }
    }
}
