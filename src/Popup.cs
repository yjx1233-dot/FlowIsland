using System;

namespace Island
{
    internal sealed partial class Host
    {
        string noticeTitle = "", noticeBody = "";
        DateTime sampleStarted;
        bool secondSample;
        readonly NoticeQueue waiting = new NoticeQueue();
        string currentKey = "";
        int sampleId;
        bool NoticeDemo { get { return scene == Scene.PrivateNotice || scene == Scene.LongNotice || scene == Scene.Burst; } }

        void DismissNotice()
        {
            bannerUntil = DateTime.MinValue;
            if (panel == PanelMode.Mini) NextNotice();
            Render();
        }

        void PublishNotice(string app, string headline, string body)
        {
            Receive(new NoticeItem("example-" + (++sampleId), app, headline, body, DateTime.UtcNow));
        }

        void Receive(NoticeItem item)
        {
            if (item.Key == currentKey) return;
            bool show = NoticeDemo ? scene != Scene.PrivateNotice : preview;
            bool keep = currentKey != "" && (bannerUntil != DateTime.MinValue ||
                panel == PanelMode.Messages || waiting.Count != 0 || pendingRead);
            if (waiting.Enqueue(item, show) && !keep) NextNotice();
        }

        bool pendingRead;
        void NextNotice()
        {
            waiting.Expire(DateTime.UtcNow);
            NoticeItem item = waiting.Pop();
            if (item == null) return;
            currentKey = item.Key;
            Find<System.Windows.Controls.ScrollViewer>("ActivityScroll").ScrollToTop();
            noticeApp = item.AppName;
            noticeTitle = item.Title;
            noticeBody = item.Body;
            noticeText = (noticeTitle + "  " + noticeBody).Trim();
            if (noticeText.Length > 160) noticeText = noticeText.Substring(0,160) + "…";
            bool popup = panel == PanelMode.Mini && (NoticeDemo || prefs.AutoPopup);
            bannerUntil = popup ? DateTime.UtcNow.AddSeconds(5) : DateTime.MinValue;
            pendingRead = !popup && !NoticeDemo && panel != PanelMode.Messages;
            clearAt = item.CreatedUtc + NoticeQueue.Lifetime;
        }

        void AdvanceNotices()
        {
            var now = DateTime.UtcNow;
            waiting.Expire(now);
            if (currentKey != "" && now >= clearAt) EmptyCurrent();
            if (currentKey == "") { if (waiting.Count > 0) NextNotice(); return; }
            if (panel == PanelMode.Messages) pendingRead = false;
            if (panel == PanelMode.Mini && pendingRead && prefs.AutoPopup)
            {
                pendingRead = false;
                bannerUntil = now.AddSeconds(5);
            }
            if (panel == PanelMode.Mini && !pendingRead && now >= bannerUntil && waiting.Count > 0)
                NextNotice();
        }

        void DrawPopup(bool visible)
        {
            ShowPart("Popup",visible);
            Label("PopupQueue", !visible ? "" : waiting.Count == 0 ? "刚刚" : "还有 " + waiting.Count + " 条");
            Label("PopupApp", visible ? noticeApp : "");
            Label("PopupTitle", !visible ? "" : noticeText == "" ? "收到新通知" :
                noticeTitle == "" ? "新消息" : noticeTitle);
            Label("PopupText", !visible ? "" : noticeText == "" ? "正文已隐藏" : noticeBody);
            ShowPart("PopupText", visible && (noticeText == "" || noticeBody.Length != 0));
        }

        void StartNoticeSample()
        {
            secondSample = false;
            if (scene == Scene.PrivateNotice) PublishNotice("演示 · 消息", "", "");
            if (scene == Scene.LongNotice) PublishNotice("演示 · 日历","设计评审改到明天下午 2:30",
                "地点改到三楼玻璃会议室。请带上最新版原型，先演示下载提醒，再讨论通知记录如何保留。");
            if (scene == Scene.Burst) PublishNotice("演示 · 文件","第一条  ·  上传完成","设计稿已同步到项目文件夹。");
        }
    }
}
