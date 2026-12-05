using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Windows.Forms;
using Khorshid;

static class CalendarTests
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    [STAThread]
    static void Main(string[] args)
    {
        const string fixture = @"{""nextPageToken"":""next"",""items"":[
          {""id"":""recurring_1"",""recurringEventId"":""recurring"",""summary"":""Overnight"",
           ""start"":{""dateTime"":""2026-12-01T23:30:00+03:30""},""end"":{""dateTime"":""2026-12-02T00:30:00+03:30""},
           ""hangoutLink"":""https://meet.google.com/abc-defg-hij""},
          {""id"":""holiday"",""summary"":""All day"",""start"":{""date"":""2026-12-02""},""end"":{""date"":""2026-12-03""}},
          {""id"":""declined"",""attendees"":[{""self"":true,""responseStatus"":""declined""}],
           ""start"":{""date"":""2026-12-02""},""end"":{""date"":""2026-12-03""}},
          {""id"":""cancel"",""status"":""cancelled"",""start"":{""date"":""2026-12-02""},""end"":{""date"":""2026-12-03""}},
          {""id"":""later"",""start"":{""dateTime"":""2026-12-02T17:00:00Z""},""end"":{""dateTime"":""2026-12-02T18:00:00Z""},
           ""conferenceData"":{""entryPoints"":[{""entryPointType"":""phone"",""uri"":""tel:+123""},
           {""entryPointType"":""video"",""uri"":""https://meet.google.com/fgh-jklm-nop""}]}}
        ]}";
        string page;
        var events = GoogleCalendarApi.ReadEvents(fixture, out page);
        Check(page == "next" && events.Count == 3, "Preserve pagination and remove canceled and declined events");
        var iran = TimeZoneInfo.CreateCustomTimeZone("Fixture", TimeSpan.FromMinutes(210), "Fixture", "Fixture");
        var day = new DateTime(2026, 12, 2);
        var agenda = CalendarEvent.ForDay(events, day, iran);
        Check(agenda.Count == 3 && agenda[0].AllDay && agenda[1].Id == "recurring_1", "All-day first, then overnight and timed events");
        Check(CalendarEvent.ForDay(events, day.AddDays(-1), iran).Count == 1, "Overnight event also appears on first local day");
        Check(CalendarEvent.ForDay(events, day.AddDays(1), iran).Count == 0, "All-day end date is exclusive");
        Check(CalendarEvent.ForDay(events, day, TimeZoneInfo.Utc).Count == 2, "Time-zone changes affect timed events only");
        Check(events[0].MeetUrl != null && events[2].MeetUrl != null, "Use both supported Meet link fields");
        Check(CalendarEvent.ValidMeetUrl("http://meet.google.com/abc") == null &&
              CalendarEvent.ValidMeetUrl("https://meet.google.com.evil.example/abc") == null &&
              CalendarEvent.ValidMeetUrl("https://meet.google.com@evil.example/abc") == null, "Reject unsafe Meet URLs");
        var first = events[0];
        var notified = new HashSet<string>();
        Check(CalendarEvent.NextToday(events, first.Start.AddMinutes(1), iran) == first, "Show an in-progress event today");
        Check(CalendarEvent.NextToday(events, first.End, iran) == events[2], "After an event ends, show the next event today");
        var repeat = new CalendarEvent { Id = "recurring_2", Title = first.Title,
            Start = first.Start.AddDays(3), End = first.End.AddDays(3) };
        Check(CalendarEvent.NextToday(new[] { first, repeat }, first.End, iran) == null,
            "The popup stays empty when today's event has ended and the next occurrence is days away");
        Check(CalendarEvent.ForAgenda(new[] { first, repeat }, day, first.End, iran).Count == 0,
            "Today's expanded agenda drops events as they end");
        Check(CalendarEvent.ForAgenda(new[] { first, repeat }, day.AddDays(-1), first.End, iran).Count == 1,
            "A selected past date retains its event history");
        var near = new CalendarEvent { Id = "near", Start = first.End.AddMinutes(30), End = first.End.AddMinutes(45) };
        Check(CalendarEvent.NextForWidget(new[] { first, repeat, near }, first.End) == near,
            "The widget includes an event starting exactly 30 minutes from now");
        Check(CalendarEvent.NextForWidget(new[] { first, repeat, near }, first.End.AddSeconds(-1)) == null,
            "The widget excludes meetings outside the join window and events beyond the next 30 minutes");
        var afterStart = first.Start.AddMinutes(9);
        var upcoming = new CalendarEvent { Start = afterStart.AddMinutes(2), End = afterStart.AddMinutes(30) };
        Check(CalendarEvent.NextForWidget(new[] { upcoming, first }, afterStart) == first,
            "Keep the started Meet available ahead of a later event");
        Check(CalendarEvent.NextForWidget(new[] { first }, first.Start.AddMinutes(10)) == null,
            "Hide the started Meet when the ten-minute join window ends");
        Check(CalendarEvent.NextForWidget(new[] { first }, first.Start.AddSeconds(1)) == first,
            "Do not drop the Meet immediately after it starts");
        var shortMeet = new CalendarEvent { Start = first.Start, End = first.Start.AddMinutes(5), MeetUrl = first.MeetUrl };
        Check(CalendarEvent.NextForWidget(new[] { shortMeet }, shortMeet.End) == null,
            "Do not show a Meet that ended within the join window");
        Check(CalendarEvent.NextForWidget(new[] { upcoming }, upcoming.Start.AddMinutes(1)) == null,
            "A started event without a Meet link does not use the join window");
        Check(first.ReminderDue(first.Start, false, notified), "Notify at the start");
        notified.Add(first.ReminderKey);
        Check(!first.ReminderDue(first.Start.AddSeconds(1), false, notified), "Deduplicate a reminder");
        first.Start = first.Start.AddMinutes(5);
        Check(first.ReminderDue(first.Start.AddMinutes(1), true, notified), "A rescheduled occurrence can notify");
        Check(!first.ReminderDue(first.Start.AddMinutes(3), true, notified), "Skip older missed reminders");
        Check(!events[1].ReminderDue(first.Start, false, notified), "All-day events never notify");
        CheckApi(fixture, day);
        CheckLoopback();
        CheckViews(first, agenda);
        Console.WriteLine("Calendar fixtures passed.");
        if (args.Contains("--notification-smoke")) CheckNotification(first);
    }

    static void CheckApi(string fixture, DateTime day)
    {
        var fixtureServer = new CalendarHttpFixture(fixture);
        using (var http = new HttpClient(fixtureServer))
        {
            var api = new GoogleCalendarApi("fake-client", "fake-secret", http);
            api.Restore("original-refresh-token");
            var events = api.ListAsync(day, day.AddDays(1), TimeZoneInfo.Utc, CancellationToken.None).GetAwaiter().GetResult();
            Check(fixtureServer.Requests == 5 && events.Count == 3, "Refresh, retry an expired access token, and follow pagination");
            Check(api.RefreshToken == "rotated-refresh-token", "Keep a rotated refresh token");
            try
            {
                api.ListAsync(day, day.AddDays(1), TimeZoneInfo.Utc, CancellationToken.None).GetAwaiter().GetResult();
                throw new Exception("Revoked access should require reconnection");
            }
            catch (CalendarAuthorizationExpiredException) { }
        }
    }

    sealed class CalendarHttpFixture : HttpMessageHandler
    {
        readonly string fixture;
        public int Requests;

        public CalendarHttpFixture(string fixture) { this.fixture = fixture; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Requests++;
            if (request.Method == HttpMethod.Post)
            {
                var args = HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync());
                Check(request.RequestUri.Host == "oauth2.googleapis.com" && args["grant_type"] == "refresh_token",
                    "Refresh through Google's OAuth endpoint");
                if (Requests > 5)
                {
                    Check(args["refresh_token"] == "rotated-refresh-token", "Reuse the rotated token");
                    return Payload(HttpStatusCode.BadRequest, @"{""error"":""invalid_grant""}");
                }
                return Requests == 1
                    ? Payload(HttpStatusCode.OK, @"{""access_token"":""first"",""expires_in"":3600}")
                    : Payload(HttpStatusCode.OK, @"{""access_token"":""second"",""expires_in"":3600,
                        ""refresh_token"":""rotated-refresh-token""}");
            }
            var query = HttpUtility.ParseQueryString(request.RequestUri.Query);
            Check(request.RequestUri.Host == "www.googleapis.com" &&
                request.RequestUri.AbsolutePath.EndsWith("/calendars/primary/events") &&
                query["singleEvents"] == "true" && query["orderBy"] == "startTime", "Fetch expanded primary calendar events");
            Check(query["fields"] == "nextPageToken,items(id,summary,status,start(date,dateTime),end(date,dateTime),"
                + "attendees(self,responseStatus),hangoutLink,conferenceData(entryPoints(entryPointType,uri)))",
                "Send a complete Calendar API field selector, including Meet links");
            string access = request.Headers.Authorization.Parameter;
            if (Requests == 2 || Requests == 6) return Payload(HttpStatusCode.Unauthorized, "{}");
            Check(access == "second", "Use the refreshed access token");
            if (Requests == 4) return Payload(HttpStatusCode.OK, fixture);
            Check(query["pageToken"] == "next", "Send the next page token");
            return Payload(HttpStatusCode.OK, @"{""items"":[]}");
        }

        static HttpResponseMessage Payload(HttpStatusCode status, string json)
        {
            return new HttpResponseMessage(status) { Content = new StringContent(json) };
        }
    }

    static void CheckLoopback()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        using (timeout.Token.Register(listener.Stop))
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var response = GoogleCalendarApi.ReceiveCodeAsync(listener, "expected", timeout.Token);
            Check(Callback(port, "wrong", timeout.Token).Contains("400 Bad Request"), "Reject a callback with the wrong state");
            Check(Callback(port, "expected", timeout.Token).Contains("200 OK"), "Accept the expected callback");
            Check(response.GetAwaiter().GetResult() == "fake+code", "Read the browser's authorization code");
        }
    }

    static string Callback(int port, string state, CancellationToken cancellation)
    {
        using (var client = new TcpClient())
        using (cancellation.Register(client.Close))
        {
            client.Connect(IPAddress.Loopback, port);
            using (var stream = client.GetStream())
            {
                var request = Encoding.ASCII.GetBytes("GET /oauth2/callback?state=" + state +
                    "&code=fake%2Bcode HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                stream.Write(request, 0, request.Length);
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }
    }

    static void CheckViews(CalendarEvent upcoming, List<CalendarEvent> agenda)
    {
        Application.EnableVisualStyles();
        foreach (bool dark in new[] { false, true })
        {
            Theme.ForceDark = dark;
            using (var popup = new CalendarPopup())
            using (var widget = new DesktopWidget())
            {
                int popupHeight = popup.Height, widgetHeight = widget.Height;
                popup.UpdateCalendarRow(true, upcoming, "");
                widget.UpdateCalendarRow(true, upcoming, "");
                Check(popup.Height > popupHeight && widget.Height > widgetHeight, "Show compact events on both surfaces");
                popup.AgendaDayChanged += day => popup.UpdateAgenda(agenda, "");
                widget.OpenAgenda += (sender, args) => popup.ShowNear(new Point(100, 100), true);
                widget.Show();
                widget.Controls.OfType<AgendaRow>().Single().Controls.OfType<Button>()
                    .Single(button => button.Text == "رویدادها").PerformClick();
                Check(popup.AgendaDay == DateTime.Today && popup.AgendaExpanded, "Expand the shared agenda to today");
                var calendarButtons = popup.Controls.OfType<PillButton>().ToArray();
                var widgetButtons = widget.Controls.OfType<AgendaRow>().Single().Controls.OfType<PillButton>().ToArray();
                Check(calendarButtons.Length == 3 && widgetButtons.Length == 2 &&
                    calendarButtons.Single(button => button.Text == "امروز").Height ==
                    widgetButtons.Single(button => button.Text == "رویدادها").Height,
                    "Calendar and widget actions share the same pill height");
                var rows = popup.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<AgendaRow>().ToArray();
                Check(rows.Length == 3 && rows.Count(row => row.Controls.OfType<Button>()
                    .Any(button => button.Visible && button.Text == "ورود به گوگل میت")) == 2, "Show Persian join buttons only for Meet events");
                popup.UpdateCalendarRow(true, upcoming, "");
                var header = popup.Controls.OfType<AgendaRow>().Single();
                Check(!header.Controls.OfType<Button>().Any(button => button.Visible && button.Text == "ورود به گوگل میت"),
                    "The expanded agenda doesn't repeat the compact Meet action");
                popup.UpdateAgenda(Enumerable.Repeat(upcoming, 12).ToList(), "");
                var list = popup.Controls.OfType<FlowLayoutPanel>().Single();
                Check(list.VerticalScroll.Visible && !list.HorizontalScroll.Visible, "Long agendas scroll vertically only");
                popup.UpdateCalendarRow(true, null, "");
                popup.UpdateAgenda(new List<CalendarEvent>(), "");
                Check(popup.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Label>().Any(label => label.Text == AgendaRow.NoEventsToday),
                    "Show the requested Persian empty message in the expanded popup");
                popup.ShowNear(new Point(100, 100));
                popup.UpdateCalendarRow(true, null, "");
                Check(popup.Controls.OfType<AgendaRow>().Single().Controls.OfType<Label>().Any(label => label.Text == AgendaRow.NoEventsToday),
                    "Show the requested Persian empty message in the compact popup");
                using (var image = new Bitmap(popup.Width, popup.Height))
                    popup.DrawToBitmap(image, new Rectangle(0, 0, image.Width, image.Height));
                popup.UpdateCalendarRow(false, null, "");
                int occupiedHeight = widget.Height;
                widget.UpdateCalendarRow(true, null, "");
                Check(widget.Height < occupiedHeight, "An empty widget reclaims the event space");
                widget.UpdateCalendarRow(false, null, "");
                Check(popup.Height == popupHeight && widget.Height == widgetHeight, "Collapse both surfaces on disconnect");
            }
        }
        Theme.ForceDark = null;
    }

    static void CheckNotification(CalendarEvent item)
    {
        using (var tray = new NotifyIcon { Icon = SystemIcons.Information, Visible = true })
        using (var timer = new System.Windows.Forms.Timer { Interval = 8000 })
        using (var context = new ApplicationContext())
        {
            bool shown = false;
            tray.BalloonTipShown += (sender, args) => { shown = true; context.ExitThread(); };
            timer.Tick += (sender, args) => context.ExitThread();
            timer.Start();
            TrayApp.ShowReminders(tray, new List<CalendarEvent> { item });
            Application.Run(context);
            Check(shown, "Windows did not report displaying the fixture notification");
            Console.WriteLine("Windows reported displaying the fixture notification.");
        }
    }
}
