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
        static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);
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

        public CalendarEvent Next(DateTimeOffset now)
        {
            var limit = CalendarEvent.DayStart(TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(31), zone);
            return CalendarEvent.Next(rolling.Where(e => e.Start < limit), now);
        }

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

        public List<CalendarEvent> EventsFor(DateTime day, out string status)
        {
            status = CompactStatus;
            if (!Connected) return new List<CalendarEvent>();
            if (rollingDay != DateTime.MinValue && day >= rollingDay && day < rollingDay.AddDays(31))
                return CalendarEvent.ForDay(rolling, day, zone);
            if (extraDay == day)
            {
                status = attemptedDay == day && extraFailed ? "به‌روزرسانی این روز ناموفق بود" : "";
                return CalendarEvent.ForDay(extra, day, zone);
            }
            status = attemptedDay == day && extraFailed ? "دریافت رویدادهای این روز ناموفق بود"
                : rollingFailed && lastSuccess == DateTimeOffset.MinValue ? CompactStatus : "در حال دریافت رویدادها…";
            return new List<CalendarEvent>();
        }

        public List<CalendarEvent> TakeReminders(DateTimeOffset now)
        {
            var due = new List<CalendarEvent>();
            if (!Connected || wakePending || now - lastSuccess > TimeSpan.FromMinutes(15)) return due;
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

    sealed class AgendaRow : Panel
    {
        readonly Label title = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes };
        readonly Label time = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes };
        readonly Button join = FlatButton("ورود به Meet");
        readonly Button expand = FlatButton("رویدادها");
        readonly int height;
        readonly float scale;
        readonly bool expandable;
        readonly Font titleFont, timeFont;
        string meetUrl;

        public AgendaRow(float scale, Action toggle)
        {
            this.scale = scale;
            expandable = toggle != null;
            height = Px(48);
            Height = height;
            titleFont = title.Font = Ui.F(12 * scale, false);
            timeFont = time.Font = Ui.F(11 * scale, false);
            join.Font = expand.Font = titleFont;
            Controls.AddRange(new Control[] { title, time, join, expand });
            expand.Visible = expandable;
            if (toggle != null) expand.Click += (s, e) => toggle();
            join.Click += (s, e) => OpenMeet(meetUrl);
        }

        public void UpdateRow(CalendarEvent item, DateTime day, string status, Theme theme, bool expanded)
        {
            string link = item == null ? null : item.MeetUrl;
            title.Text = item == null ? "رویداد زمان‌دار پیش رو نیست" : item.Title;
            time.Text = item == null ? status : item.LocalTime(day) + (status.Length == 0 ? "" : " • " + status);
            if (item == null && status.Length != 0) { title.Text = status; time.Text = ""; }
            meetUrl = link;
            join.Visible = link != null;
            expand.Text = expanded ? "بستن" : "رویدادها";
            BackColor = theme.Bg;
            title.ForeColor = theme.Text;
            time.ForeColor = theme.Muted;
            ApplyButton(join, theme);
            ApplyButton(expand, theme);
            PositionControls();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (title != null && height != 0) PositionControls();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            if (titleFont != null) titleFont.Dispose();
            if (timeFont != null) timeFont.Dispose();
        }

        void PositionControls()
        {
            int x = Px(4), y = Px(9), buttonHeight = Px(29);
            if (expandable)
            {
                expand.SetBounds(x, y, Px(62), buttonHeight);
                x += Px(68);
            }
            if (meetUrl != null)
            {
                join.SetBounds(x, y, Px(90), buttonHeight);
                x += Px(96);
            }
            int width = Math.Max(0, Width - x - Px(5));
            title.SetBounds(x, Px(2), width, Px(23));
            time.SetBounds(x, Px(24), width, Px(19));
        }

        int Px(float value) { return (int)Math.Round(value * scale); }

        static Button FlatButton(string text)
        {
            return new Button { Text = text, AutoEllipsis = true, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
        }

        static void ApplyButton(Button button, Theme theme)
        {
            button.ForeColor = theme.Text;
            button.BackColor = theme.Bg;
            button.FlatAppearance.BorderColor = theme.Line;
            button.FlatAppearance.MouseOverBackColor = theme.Hover;
        }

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
