using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;

namespace Khorshid
{
    sealed class CalendarEvent
    {
        public string Id, Title, MeetUrl;
        public DateTimeOffset Start, End;
        public DateTime StartDate, EndDate;
        public bool AllDay;

        public string ReminderKey
        {
            get
            {
                using (var sha = SHA256.Create())
                {
                    string ticks = Start.UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture);
                    return ticks + ":" + Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(Id + ":" + ticks)));
                }
            }
        }

        public bool ReminderDue(DateTimeOffset now, bool catchingUp, HashSet<string> notified)
        {
            TimeSpan late = now - Start;
            return !AllDay && late >= TimeSpan.Zero && late <= TimeSpan.FromMinutes(2)
                && (!catchingUp || now < End) && !notified.Contains(ReminderKey);
        }

        public static List<CalendarEvent> ForDay(IEnumerable<CalendarEvent> events, DateTime day, TimeZoneInfo zone)
        {
            DateTimeOffset from = DayStart(day, zone), to = DayStart(day.AddDays(1), zone);
            return events.Where(e => e.AllDay ? e.StartDate <= day.Date && e.EndDate > day.Date
                : e.Start < to && (e.End > from || e.Start >= from))
                .OrderBy(e => !e.AllDay).ThenBy(e => e.Start).ToList();
        }

        public static DateTimeOffset DayStart(DateTime day, TimeZoneInfo zone)
        {
            var midnight = DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified);
            while (zone.IsInvalidTime(midnight)) midnight = midnight.AddMinutes(1);
            TimeSpan offset = zone.IsAmbiguousTime(midnight) ? zone.GetAmbiguousTimeOffsets(midnight).Max()
                : zone.GetUtcOffset(midnight);
            return new DateTimeOffset(midnight, offset);
        }

        public static List<CalendarEvent> ForAgenda(IEnumerable<CalendarEvent> events, DateTime day, DateTimeOffset now, TimeZoneInfo zone)
        {
            if (day.Date == TimeZoneInfo.ConvertTime(now, zone).Date)
                events = events.Where(e => e.AllDay || e.End > now || e.Start > now);
            return ForDay(events, day, zone);
        }

        public static CalendarEvent NextToday(IEnumerable<CalendarEvent> events, DateTimeOffset now, TimeZoneInfo zone)
        {
            var today = ForAgenda(events, TimeZoneInfo.ConvertTime(now, zone).Date, now, zone);
            return today.FirstOrDefault(e => !e.AllDay) ?? today.FirstOrDefault();
        }

        public static CalendarEvent NextForWidget(IEnumerable<CalendarEvent> events, DateTimeOffset now)
        {
            DateTimeOffset limit = now.AddMinutes(30);
            DateTimeOffset joinCutoff = now.AddMinutes(-10);
            return events.Where(e => !e.AllDay && e.Start <= limit && e.End > now &&
                (e.Start >= now || (e.MeetUrl != null && e.Start > joinCutoff)))
                .OrderBy(e => e.Start).FirstOrDefault();
        }

        public string LocalTime(DateTime day, bool compact)
        {
            if (AllDay) return "تمام‌روز";
            DateTime local = Start.LocalDateTime;
            string time = Persian.Digits(local.ToString("HH:mm", CultureInfo.InvariantCulture));
            if (local.Date == day.Date) return time;
            if (compact && local.Date > day.Date)
                return "نوبت بعدی، " + Persian.WeekDays[Persian.Col(local)] + " " + Persian.ShortDate(local) + "، " + time;
            return Persian.ShortDate(local) + "، " + time;
        }

        public static string ValidMeetUrl(string value)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps
                && string.Equals(uri.Host, "meet.google.com", StringComparison.OrdinalIgnoreCase)
                && uri.IsDefaultPort && uri.UserInfo.Length == 0
                && uri.AbsolutePath.Length > 1 ? uri.AbsoluteUri : null;
        }
    }

    sealed class GoogleCalendarApi
    {
        const string Scope = "https://www.googleapis.com/auth/calendar.events.owned.readonly";
        const string TokenUrl = "https://oauth2.googleapis.com/token";
        const string EventsUrl = "https://www.googleapis.com/calendar/v3/calendars/primary/events";
        const string Fields = "nextPageToken,items(id,summary,status,start(date,dateTime),end(date,dateTime),"
            + "attendees(self,responseStatus),hangoutLink,conferenceData(entryPoints(entryPointType,uri)))";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly HttpClient DefaultHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(20) };

        readonly string clientId, clientSecret;
        readonly HttpClient http;
        string accessToken;
        DateTimeOffset expires;
        public string RefreshToken { get; private set; }
        public string ClientId { get { return clientId; } }

        internal GoogleCalendarApi(string id, string secret, HttpClient http)
        {
            clientId = id;
            clientSecret = secret;
            this.http = http;
        }

        public static GoogleCalendarApi LoadConfig()
        {
            try
            {
                string path = Path.Combine(CalendarStorage.DirectoryPath, "google-oauth.json");
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Khorshid.GoogleOAuth")
                    ?? (File.Exists(path) ? File.OpenRead(path) : null))
                {
                    if (stream == null) return null;
                    using (var reader = new StreamReader(stream))
                    {
                        var data = Object(Parse(reader.ReadToEnd()), "installed");
                        string id = String(data, "client_id"), secret = String(data, "client_secret");
                        return string.IsNullOrWhiteSpace(id) || !id.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal)
                            || string.IsNullOrWhiteSpace(secret)
                            ? null : new GoogleCalendarApi(id, secret, DefaultHttp);
                    }
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public void Restore(string refreshToken) { RefreshToken = refreshToken; }

        public async Task AuthorizeAsync(CancellationToken cancellation)
        {
            string verifier = RandomString(), state = RandomString(), challenge, redirect, code;
            using (var sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            var listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
            listener.Start();
            try
            {
                redirect = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/oauth2/callback";
                var args = new Dictionary<string, string> {
                    { "client_id", clientId }, { "redirect_uri", redirect }, { "response_type", "code" },
                    { "scope", Scope }, { "access_type", "offline" }, { "prompt", "consent select_account" },
                    { "state", state }, { "code_challenge", challenge }, { "code_challenge_method", "S256" }
                };
                Process.Start("https://accounts.google.com/o/oauth2/v2/auth?" + Query(args));
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(TimeSpan.FromMinutes(3));
                    using (timeout.Token.Register(listener.Stop))
                    {
                        try { code = await ReceiveCodeAsync(listener, state, timeout.Token); }
                        catch (SocketException) { timeout.Token.ThrowIfCancellationRequested(); throw; }
                        catch (ObjectDisposedException) { timeout.Token.ThrowIfCancellationRequested(); throw; }
                    }
                }
            }
            finally { listener.Stop(); }
            await GetTokenAsync(new Dictionary<string, string> {
                { "grant_type", "authorization_code" }, { "code", code },
                { "redirect_uri", redirect }, { "code_verifier", verifier }
            }, cancellation);
            if (string.IsNullOrEmpty(RefreshToken)) throw new InvalidDataException("Google did not return offline access.");
        }

        internal static async Task<string> ReceiveCodeAsync(TcpListener listener, string state, CancellationToken cancellation)
        {
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                using (TcpClient client = await listener.AcceptTcpClientAsync())
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                using (timeout.Token.Register(client.Close))
                using (NetworkStream stream = client.GetStream())
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    try
                    {
                        string target = await ReadTargetAsync(stream, timeout.Token);
                        var query = target.StartsWith("/oauth2/callback?", StringComparison.Ordinal)
                            ? HttpUtility.ParseQueryString(target.Substring(target.IndexOf('?') + 1)) : null;
                        bool valid = query != null && query["state"] == state;
                        string code = valid ? query["code"] : null;
                        bool refused = valid && !string.IsNullOrEmpty(query["error"]);
                        string body = code != null ? "Khorshid will open your agenda when sign-in finishes. You can close this tab."
                            : refused ? "Google Calendar authorization was canceled. Return to Khorshid."
                            : "Invalid authorization response.";
                        string status = code != null || refused ? "200 OK" : "400 Bad Request";
                        byte[] bytes = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: text/plain\r\n"
                            + "Cache-Control: no-store\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n" + body);
                        await stream.WriteAsync(bytes, 0, bytes.Length, timeout.Token);
                        if (refused) throw new OperationCanceledException();
                        if (!string.IsNullOrEmpty(code)) return code;
                    }
                    catch (IOException) { cancellation.ThrowIfCancellationRequested(); }
                    catch (ObjectDisposedException) { cancellation.ThrowIfCancellationRequested(); }
                    catch (OperationCanceledException)
                    {
                        if (!timeout.IsCancellationRequested) throw;
                        cancellation.ThrowIfCancellationRequested();
                    }
                }
            }
        }

        static async Task<string> ReadTargetAsync(NetworkStream stream, CancellationToken cancellation)
        {
            var buffer = new byte[8192];
            int used = 0;
            while (used < buffer.Length)
            {
                int count = await stream.ReadAsync(buffer, used, buffer.Length - used, cancellation);
                if (count == 0) break;
                used += count;
                string request = Encoding.ASCII.GetString(buffer, 0, used);
                if (!request.Contains("\r\n\r\n")) continue;
                var first = request.Substring(0, request.IndexOf("\r\n", StringComparison.Ordinal)).Split(' ');
                return first.Length == 3 && first[0] == "GET" ? first[1] : "";
            }
            return "";
        }

        async Task GetTokenAsync(Dictionary<string, string> form, CancellationToken cancellation)
        {
            form.Add("client_id", clientId);
            form.Add("client_secret", clientSecret);
            using (var content = new FormUrlEncodedContent(form))
            using (var response = await http.PostAsync(TokenUrl, content, cancellation))
            {
                string text = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode == HttpStatusCode.BadRequest && String(Parse(text), "error") == "invalid_grant")
                        throw new CalendarAuthorizationExpiredException();
                    response.EnsureSuccessStatusCode();
                }
                var result = Parse(text);
                string access = String(result, "access_token");
                if (string.IsNullOrEmpty(access)) throw new InvalidDataException("Missing Google access token.");
                string scopes = String(result, "scope");
                if (!string.IsNullOrEmpty(scopes) && !scopes.Split(' ').Contains(Scope))
                    throw new CalendarAuthorizationExpiredException();
                object seconds;
                int lifetime;
                if (!result.TryGetValue("expires_in", out seconds) ||
                    !int.TryParse(Convert.ToString(seconds, Inv), out lifetime)) lifetime = 300;
                accessToken = access;
                expires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(0, lifetime - 60));
                string refresh = String(result, "refresh_token");
                if (!string.IsNullOrEmpty(refresh)) RefreshToken = refresh;
            }
        }

        async Task RefreshAccessAsync(CancellationToken cancellation)
        {
            if (string.IsNullOrEmpty(RefreshToken)) throw new CalendarAuthorizationExpiredException();
            await GetTokenAsync(new Dictionary<string, string> {
                { "grant_type", "refresh_token" }, { "refresh_token", RefreshToken }
            }, cancellation);
        }

        public async Task<List<CalendarEvent>> ListAsync(DateTime start, DateTime end, TimeZoneInfo zone, CancellationToken cancellation)
        {
            var events = new Dictionary<string, CalendarEvent>();
            string page = "";
            var args = new Dictionary<string, string> {
                { "singleEvents", "true" }, { "orderBy", "startTime" }, { "showDeleted", "false" }, { "fields", Fields },
                { "timeZone", "UTC" },
                // Google evaluates all-day query overlap in the calendar's zone. Pad for zone differences
                // and apply the actual date window when displaying the results.
                { "timeMin", CalendarEvent.DayStart(start.AddDays(-2), zone).ToString("o", Inv) },
                { "timeMax", CalendarEvent.DayStart(end.AddDays(2), zone).ToString("o", Inv) }
            };
            do
            {
                if (string.IsNullOrEmpty(accessToken) || expires <= DateTimeOffset.UtcNow)
                    await RefreshAccessAsync(cancellation);
                args["pageToken"] = page;
                string url = EventsUrl + "?" + Query(args);
                string json = await GetEventsAsync(url, cancellation);
                if (json == null)
                {
                    await RefreshAccessAsync(cancellation);
                    json = await GetEventsAsync(url, cancellation);
                    if (json == null) throw new CalendarAuthorizationExpiredException();
                }
                foreach (var item in ReadEvents(json, out page)) events[item.Id] = item;
            } while (!string.IsNullOrEmpty(page));
            return events.Values.ToList();
        }

        async Task<string> GetEventsAsync(string url, CancellationToken cancellation)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
                using (var response = await http.SendAsync(request, cancellation))
                {
                    if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsStringAsync();
                }
            }
        }

        public static List<CalendarEvent> ReadEvents(string json, out string page)
        {
            var data = Parse(json);
            page = String(data, "nextPageToken");
            var result = new List<CalendarEvent>();
            foreach (var item in Objects(data, "items"))
            {
                string id = String(item, "id");
                if (string.IsNullOrEmpty(id) || String(item, "status") == "cancelled" ||
                    Objects(item, "attendees").Any(a => Equals(Value(a, "self"), true) && String(a, "responseStatus") == "declined"))
                    continue;
                var start = Object(item, "start");
                var end = Object(item, "end");
                var value = new CalendarEvent { Id = id, Title = String(item, "summary") };
                if (string.IsNullOrWhiteSpace(value.Title)) value.Title = "رویداد بدون عنوان";
                value.Title = value.Title.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
                value.AllDay = DateTime.TryParseExact(String(start, "date"), "yyyy-MM-dd", Inv, DateTimeStyles.None, out value.StartDate);
                if (value.AllDay)
                {
                    if (!DateTime.TryParseExact(String(end, "date"), "yyyy-MM-dd", Inv, DateTimeStyles.None, out value.EndDate)
                        || value.EndDate <= value.StartDate) continue;
                }
                else if (!DateTimeOffset.TryParse(String(start, "dateTime"), Inv, DateTimeStyles.AssumeUniversal, out value.Start) ||
                    !DateTimeOffset.TryParse(String(end, "dateTime"), Inv, DateTimeStyles.AssumeUniversal, out value.End) || value.End < value.Start)
                    continue;

                value.MeetUrl = Objects(Object(item, "conferenceData"), "entryPoints")
                    .Where(e => String(e, "entryPointType") == "video")
                    .Select(e => CalendarEvent.ValidMeetUrl(String(e, "uri"))).FirstOrDefault(uri => uri != null)
                    ?? CalendarEvent.ValidMeetUrl(String(item, "hangoutLink"));
                result.Add(value);
            }
            return result;
        }

        static Dictionary<string, object> Parse(string json)
        {
            var result = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            if (result == null) throw new InvalidDataException("Invalid Google response.");
            return result;
        }

        static object Value(Dictionary<string, object> source, string key)
        {
            object value;
            return source != null && source.TryGetValue(key, out value) ? value : null;
        }

        static string String(Dictionary<string, object> source, string key) { return Value(source, key) as string; }
        static Dictionary<string, object> Object(Dictionary<string, object> source, string key)
        {
            return Value(source, key) as Dictionary<string, object>;
        }

        static IEnumerable<Dictionary<string, object>> Objects(Dictionary<string, object> source, string key)
        {
            var array = Value(source, key) as System.Collections.IEnumerable;
            return array == null ? Enumerable.Empty<Dictionary<string, object>>() : array.OfType<Dictionary<string, object>>();
        }

        static string Query(Dictionary<string, string> args)
        {
            return string.Join("&", args.Where(p => !string.IsNullOrEmpty(p.Value))
                .Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        }

        static string Base64Url(byte[] value) { return Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        static string RandomString()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return Base64Url(bytes);
        }
    }

    sealed class CalendarAuthorizationExpiredException : Exception { }

    static class CalendarStorage
    {
        public static readonly string DirectoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Khorshid");
        const string TokenFile = "google-token.dat", RemindersFile = "google-reminders.dat";

        public static string ReadToken(string id)
        {
            string value = Read(TokenFile);
            string prefix = id + "\n";
            return value.StartsWith(prefix, StringComparison.Ordinal) ? value.Substring(prefix.Length) : null;
        }

        public static void WriteToken(string id, string token) { Write(TokenFile, id + "\n" + token); }
        public static HashSet<string> ReadReminders()
        {
            return new HashSet<string>(Read(RemindersFile).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }
        public static void WriteReminders(HashSet<string> keys) { Write(RemindersFile, string.Join("\n", keys)); }
        public static void Clear()
        {
            try
            {
                File.Delete(Path.Combine(DirectoryPath, TokenFile));
                File.Delete(Path.Combine(DirectoryPath, RemindersFile));
                File.Delete(Path.Combine(DirectoryPath, TokenFile + ".tmp"));
                File.Delete(Path.Combine(DirectoryPath, RemindersFile + ".tmp"));
            }
            catch (DirectoryNotFoundException) { }
        }

        static string Read(string name)
        {
            try
            {
                byte[] encrypted = File.ReadAllBytes(Path.Combine(DirectoryPath, name));
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser));
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
            catch (CryptographicException) { return ""; }
        }

        static void Write(string name, string value)
        {
            Directory.CreateDirectory(DirectoryPath);
            string path = Path.Combine(DirectoryPath, name), temp = path + ".tmp";
            byte[] encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser);
            try
            {
                File.WriteAllBytes(temp, encrypted);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }
    }
}
