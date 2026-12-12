using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Khorshid
{
    sealed class CalendarConnection
    {
        static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(30);
        static readonly TimeSpan ReminderSnapshotMaxAge = RefreshInterval + TimeSpan.FromMinutes(15);
        readonly HashSet<string> notified = CalendarStorage.ReadReminders();
        GoogleCalendarApi api;
        CancellationTokenSource session;
        List<CalendarEvent> rolling = new List<CalendarEvent>(), extra = new List<CalendarEvent>();
        DateTime rollingDay, triedRollingDay, extraDay, selectedDay, attemptedDay;
        TimeZoneInfo zone = TimeZoneInfo.Local;
        DateTimeOffset rollingRefresh, extraRefresh, lastSuccess;
        string persistedToken;
        bool busy, refreshAgain, rollingFailed, extraFailed, wakePending, catchUp = true;

        public event Action Changed;
        public bool Connecting { get; private set; }
        public bool Reconnect { get; private set; }
        public bool Connected { get { return session != null && !Connecting; } }
        public bool ShowAgenda { get { return Connecting || Connected || Reconnect; } }

        public CalendarConnection()
        {
            api = GoogleCalendarApi.LoadConfig();
            if (api == null) return;
            persistedToken = CalendarStorage.ReadToken(api.ClientId);
            if (string.IsNullOrEmpty(persistedToken)) return;
            api.Restore(persistedToken);
            session = new CancellationTokenSource();
        }

        public void Close()
        {
            var old = session;
            session = null;
            if (old != null) old.Cancel();
        }

        public bool Disconnect()
        {
            Close();
            Connecting = Reconnect = busy = refreshAgain = wakePending = false;
            rollingFailed = extraFailed = false;
            rollingDay = triedRollingDay = extraDay = attemptedDay = DateTime.MinValue;
            rollingRefresh = extraRefresh = lastSuccess = DateTimeOffset.MinValue;
            persistedToken = null;
            api = null;
            rolling.Clear();
            extra.Clear();
            notified.Clear();
            RaiseChanged();
            return TryStore(CalendarStorage.Clear);
        }

        public async Task<string> ConnectAsync()
        {
            if (Connecting || Connected) return null;
            var active = GoogleCalendarApi.LoadConfig();
            if (active == null) return "پیکربندی ورود به تقویم گوگل در این نسخه موجود نیست.";
            api = active;
            var current = new CancellationTokenSource();
            session = current;
            Connecting = true;
            Reconnect = false;
            RaiseChanged();
            try
            {
                await Task.Run(() => active.AuthorizeAsync(current.Token), current.Token);
                if (session != current) return null;
                CalendarStorage.WriteToken(active.ClientId, active.RefreshToken);
                persistedToken = active.RefreshToken;
                Connecting = false;
                catchUp = true;
                RaiseChanged();
                RefreshNow();
                return null;
            }
            catch (Exception ex)
            {
                if (session != current) return null;
                Close();
                Connecting = false;
                Reconnect = true;
                RaiseChanged();
                return ex is OperationCanceledException
                    ? "ورود به تقویم گوگل لغو شد یا زمان آن به پایان رسید."
                    : "اتصال به تقویم گوگل انجام نشد. دوباره تلاش کنید.";
            }
        }

        public void SelectDay(DateTime day)
        {
            selectedDay = day.Date;
            RefreshIfDue();
        }

        public void Wake()
        {
            TimeZoneInfo.ClearCachedData();
            zone = TimeZoneInfo.Local;
            wakePending = Connected;
            catchUp = true;
            RefreshNow();
        }

        public void RefreshNow()
        {
            rollingRefresh = extraRefresh = DateTimeOffset.MinValue;
            if (busy) refreshAgain = true;
            RefreshIfDue();
        }

        public async void RefreshIfDue()
        {
            if (!Connected || busy) return;
            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;
            DateTime requested = selectedDay;
            var current = session;
            var active = api;
            var currentZone = zone;
            bool main = now >= rollingRefresh || today != triedRollingDay;
            bool outside = requested != DateTime.MinValue && (requested < today || requested >= today.AddDays(31));
            if (!main && (!outside || (requested == attemptedDay && now < extraRefresh))) return;
            DateTime from = main ? today : requested;
            DateTime to = from.AddDays(main ? 31 : 1);
            if (main)
            {
                triedRollingDay = today;
                rollingRefresh = now.Add(RefreshInterval);
            }
            else
            {
                attemptedDay = requested;
                extraRefresh = now.Add(RefreshInterval);
                extraFailed = false;
            }
            busy = true;
            try
            {
                var result = await Task.Run(() => active.ListAsync(from, to, currentZone, current.Token), current.Token);
                if (session != current || currentZone != zone) return;
                if (main)
                {
                    rolling = result;
                    rollingDay = from;
                    lastSuccess = DateTimeOffset.UtcNow;
                    rollingFailed = false;
                    if (PruneReminders(lastSuccess)) TryStore(() => CalendarStorage.WriteReminders(notified));
                }
                else if (selectedDay == requested)
                {
                    extra = result;
                    extraDay = requested;
                }
            }
            catch (CalendarAuthorizationExpiredException)
            {
                if (session != current) return;
                Disconnect();
                Reconnect = true;
                RaiseChanged();
            }
            catch (Exception)
            {
                if (session != current) return;
                if (main) rollingFailed = true;
                else if (selectedDay == requested) extraFailed = true;
            }
            finally
            {
                if (session == current)
                {
                    if (persistedToken != active.RefreshToken &&
                        TryStore(() => CalendarStorage.WriteToken(active.ClientId, active.RefreshToken)))
                        persistedToken = active.RefreshToken;
                    if (main && !refreshAgain) wakePending = false;
                    busy = false;
                    if (refreshAgain)
                    {
                        refreshAgain = false;
                        rollingRefresh = extraRefresh = DateTimeOffset.MinValue;
                    }
                    RaiseChanged();
                }
            }
        }

        public CalendarEvent NextToday(DateTimeOffset now) { return CalendarEvent.NextToday(rolling, now, zone); }
        public CalendarEvent NextForWidget(DateTimeOffset now) { return CalendarEvent.NextForWidget(rolling, now); }

        public string CompactStatus
        {
            get
            {
                if (Connecting) return "در حال اتصال به تقویم گوگل…";
                if (Reconnect) return "از منوی نوار وظیفه دوباره به گوگل متصل شوید.";
                if (rollingFailed) return "به‌روزرسانی تقویم ناموفق بود";
                return lastSuccess == DateTimeOffset.MinValue ? "در حال دریافت رویدادها…" : "";
            }
        }

        public List<CalendarEvent> EventsFor(DateTime day, DateTimeOffset now, out string status)
        {
            status = CompactStatus;
            if (!Connected) return new List<CalendarEvent>();
            if (rollingDay != DateTime.MinValue && day >= rollingDay && day < rollingDay.AddDays(31))
                return CalendarEvent.ForAgenda(rolling, day, now, zone);
            if (extraDay == day)
            {
                status = attemptedDay == day && extraFailed ? "به‌روزرسانی این روز ناموفق بود" : "";
                return CalendarEvent.ForAgenda(extra, day, now, zone);
            }
            status = attemptedDay == day && extraFailed ? "دریافت رویدادهای این روز ناموفق بود"
                : rollingFailed && lastSuccess == DateTimeOffset.MinValue ? CompactStatus : "در حال دریافت رویدادها…";
            return new List<CalendarEvent>();
        }

        public List<CalendarEvent> TakeReminders(DateTimeOffset now)
        {
            var due = new List<CalendarEvent>();
            if (!Connected || wakePending || now - lastSuccess > ReminderSnapshotMaxAge) return due;
            if (Settings.CalendarReminders)
                due.AddRange(rolling.Where(e => e.ReminderDue(now, catchUp, notified)));
            catchUp = false;
            if (due.Count == 0) return due;
            PruneReminders(now);
            foreach (var item in due) notified.Add(item.ReminderKey);
            TryStore(() => CalendarStorage.WriteReminders(notified));
            return due.OrderBy(e => e.Start).ToList();
        }

        bool PruneReminders(DateTimeOffset now)
        {
            long oldest = now.AddDays(-2).UtcDateTime.Ticks;
            return notified.RemoveWhere(key => {
                long ticks;
                return !long.TryParse(key.Split(':')[0], out ticks) || ticks < oldest;
            }) != 0;
        }

        static bool TryStore(Action action)
        {
            try { action(); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (CryptographicException) { return false; }
        }

        void RaiseChanged() { if (Changed != null) Changed(); }
    }

    sealed class AgendaLabel : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Ui.Text(e.Graphics, Text, Font, ForeColor, ClientRectangle, Align.Right, RightToLeft == RightToLeft.Yes);
        }
    }

    sealed class AgendaRow : Panel
    {
        public const string NoEventsToday = "برای امروز رویدادی وجود ندارد";
        public const int EventHeight = 56;
        readonly Label title = new AgendaLabel { AutoEllipsis = true, UseCompatibleTextRendering = true };
        readonly Label time = new AgendaLabel { RightToLeft = RightToLeft.Yes };
        readonly PillButton join, expand;
        readonly float scale;
        readonly bool expandable;
        readonly Font titleFont, timeFont, buttonFont;
        string meetUrl;
        bool showEvent;
        Color divider;
        public string EventId { get; private set; }

        public AgendaRow(float scale, Action toggle)
        {
            this.scale = scale;
            expandable = toggle != null;
            join = new PillButton("ورود به گوگل میت", scale);
            expand = new PillButton("رویدادها", scale);
            Height = Px(expandable ? 42 : EventHeight);
            titleFont = title.Font = Ui.F(13 * scale, true);
            timeFont = time.Font = Ui.F(12 * scale, false);
            buttonFont = join.Font = expand.Font = Ui.F(12 * scale, false);
            Controls.AddRange(new Control[] { title, time, join, expand });
            expand.Visible = expandable;
            if (toggle != null) expand.Click += (s, e) => toggle();
            join.Click += (s, e) => OpenMeet(meetUrl);
        }

        public void UpdateRow(CalendarEvent item, DateTime day, string status, Theme theme, bool expanded, string emptyText = "")
        {
            string link = item == null ? null : item.MeetUrl;
            EventId = item == null ? null : item.Id;
            showEvent = item != null;
            title.Text = item == null ? (status.Length == 0 ? emptyText : status) : item.Title;
            time.Text = item == null ? "" : item.LocalTime(day, expandable) + (status.Length == 0 ? "" : " • " + status);
            char firstLetter = title.Text.FirstOrDefault(char.IsLetter);
            bool rtl = firstLetter >= '\u0590' && firstLetter <= '\u08ff';
            title.RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No;
            title.AccessibleName = title.Text;
            meetUrl = link;
            join.Visible = link != null;
            join.AccessibleDescription = link == null ? "" : item.Title;
            expand.Text = expanded ? "بستن" : "رویدادها";
            expand.AccessibleName = expanded ? "بستن فهرست رویدادها" : "نمایش فهرست رویدادها";
            BackColor = theme.Bg;
            divider = theme.Line;
            title.ForeColor = theme.Text;
            time.ForeColor = theme.Muted;
            join.ApplyTheme(theme, expandable);
            expand.ApplyTheme(theme);
            Height = Px(expandable ? (showEvent ? 87 : 42) : EventHeight);
            PositionControls();
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (title != null && scale != 0) PositionControls();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!divider.IsEmpty)
                using (var pen = new Pen(divider))
                    e.Graphics.DrawLine(pen, 0, expandable ? 0 : Height - 1, Width, expandable ? 0 : Height - 1);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            if (titleFont != null) titleFont.Dispose();
            if (timeFont != null) timeFont.Dispose();
            if (buttonFont != null) buttonFont.Dispose();
        }

        void PositionControls()
        {
            int x = Px(2), buttonHeight = Px(PillButton.LogicalHeight);
            if (expandable)
            {
                expand.SetBounds(x, Px(showEvent ? 51 : 6), Px(66), buttonHeight);
                x += Px(74);
            }
            int textStart = expandable && !showEvent ? x : Px(2);
            if (meetUrl != null)
            {
                join.SetBounds(x, Px(expandable ? 51 : 12), Px(112), buttonHeight);
                if (!expandable) textStart = x + Px(118);
            }
            int width = Math.Max(0, Width - textStart - Px(5));
            title.SetBounds(textStart, Px(4), width, Px(expandable && !showEvent ? 34 : 24));
            time.SetBounds(textStart, Px(27), width, Px(23));
        }

        int Px(float value) { return (int)Math.Round(value * scale); }

        static void OpenMeet(string link)
        {
            link = CalendarEvent.ValidMeetUrl(link);
            if (link == null) return;
            try { Process.Start(link); }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show("مرورگر برای باز کردن پیوند جلسه در دسترس نیست.", "خورشید");
            }
        }

    }
}
