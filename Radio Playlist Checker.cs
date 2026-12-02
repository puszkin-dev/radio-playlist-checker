using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Radio Playlist Checker")]
[assembly: System.Reflection.AssemblyProduct("Radio Playlist Checker")]
[assembly: System.Reflection.AssemblyCompany("Grzegorz Przystupa")]
[assembly: System.Reflection.AssemblyCopyright("Grzegorz Przystupa")]
[assembly: System.Reflection.AssemblyVersion("0.5.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.5.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.5")]

internal static class RadioPlaylistChecker
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    internal static DateTime Now
    {
        get { return TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,
            "Central European Standard Time").DateTime; }
    }

    [STAThread]
    private static void Main()
    {
        ConfigureHttps();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new PlaylistWindow());
    }

    private static void ConfigureHttps()
    {
        const SecurityProtocolType systemDefault = (SecurityProtocolType)0;
        const SecurityProtocolType tls12 = (SecurityProtocolType)3072;
        const SecurityProtocolType tls13 = (SecurityProtocolType)12288;

        // Keep OS negotiation on modern installations. Replace legacy explicit defaults.
        SecurityProtocolType configured = ServicePointManager.SecurityProtocol;
        if (configured != systemDefault)
            ServicePointManager.SecurityProtocol = tls12 | (configured & tls13);
    }

    private sealed class StationGroup
    {
        public string groupName { get; set; }
        public Station[] stations { get; set; }
    }

    private sealed class Station
    {
        public int id { get; set; }
        public string name { get; set; }
        internal string Group { get; set; }
        internal string BoxPath { get; set; }
        internal DateTime? BoxLatestDate { get; set; }
        internal DateTime BoxCalendarChecked { get; set; }

        public override string ToString()
        {
            return Group == null ? name : name + " (" + Group.ToLower(Polish) + ")";
        }
    }

    private static Station[] LoadStations()
    {
        using (var stream = typeof(RadioPlaylistChecker).Assembly.GetManifestResourceStream("Stacje.json"))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            var groups = new JavaScriptSerializer().Deserialize<StationGroup[]>(reader.ReadToEnd());
            foreach (StationGroup group in groups)
                foreach (Station station in group.stations)
                    station.Group = group.groupName;

            return groups.SelectMany(group => group.stations).ToArray();
        }
    }

    private sealed class SongRow
    {
        internal readonly string Time;
        internal readonly string HistoryUrl;
        private readonly string text;

        internal SongRow(string time, string text, string historyUrl = null)
        {
            Time = time;
            this.text = text;
            HistoryUrl = historyUrl;
        }

        public override string ToString()
        {
            return text;
        }
    }

    private sealed class PlaylistExport
    {
        private readonly string station;
        private readonly string source;
        private readonly string date;
        private readonly string range;
        private readonly int? hour;
        private readonly SongRow[] tracks;

        internal PlaylistExport(Station station, DateTime date, string range, int? hour, SongRow[] tracks)
        {
            this.station = station.name;
            source = station.BoxPath == null ? "odSluchane.eu" : "Online Radio Box";
            this.date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            this.range = range;
            this.hour = hour;
            this.tracks = tracks;
        }

        internal string FileName
        {
            get
            {
                char[] invalidChars = Path.GetInvalidFileNameChars();
                string stationName = new string(station.Select(character =>
                    invalidChars.Contains(character) ? '-' : character).ToArray()).Trim();
                string fileName = stationName + " - " + date;
                if (hour.HasValue)
                    fileName += string.Format(CultureInfo.InvariantCulture,
                        " - {0:00}-00", hour.Value);
                return fileName;
            }
        }

        internal void Save(string path, int filterIndex)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".txt": filterIndex = 1; break;
                case ".csv": filterIndex = 2; break;
                case ".json": filterIndex = 3; break;
            }

            string contents;
            if (filterIndex == 3)
            {
                var serializer = new JavaScriptSerializer();
                var output = new StringBuilder();
                output.AppendLine("{");
                output.AppendLine("  \"stacja\": " + serializer.Serialize(station) + ",");
                output.AppendLine("  \"zrodlo\": " + serializer.Serialize(source) + ",");
                output.AppendLine("  \"data\": " + serializer.Serialize(date) + ",");
                output.AppendLine("  \"zakres\": " + serializer.Serialize(range) + ",");
                output.AppendLine("  \"utwory\": [");
                for (int i = 0; i < tracks.Length; i++)
                {
                    SongRow track = tracks[i];
                    output.Append("    ").Append(serializer.Serialize(new { godzina = track.Time, utwor = track.ToString() }));
                    output.AppendLine(i < tracks.Length - 1 ? "," : "");
                }
                output.AppendLine("  ]");
                output.AppendLine("}");
                contents = output.ToString();
            }
            else
            {
                var output = new StringBuilder();
                if (filterIndex == 2)
                {
                    output.AppendLine("Stacja,Źródło,Data,Zakres,Godzina,Utwór");
                    string prefix = string.Join(",", new[] { station, source, date, range }.Select(CsvCell));
                    if (tracks.Length == 0)
                        output.AppendLine(prefix + ",,");
                    foreach (SongRow track in tracks)
                        output.AppendLine(prefix + "," + CsvCell(track.Time) + "," + CsvCell(track.ToString()));
                }
                else
                {
                    output.AppendLine("Stacja: " + station);
                    output.AppendLine("Źródło: " + source);
                    output.AppendLine("Data: " + date);
                    output.AppendLine("Zakres: " + range);
                    output.AppendLine();
                    if (tracks.Length == 0)
                        output.AppendLine("Brak utworów.");
                    foreach (SongRow track in tracks)
                        output.AppendLine(track.Time + ": " + track);
                }
                contents = output.ToString();
            }

            File.WriteAllText(path, contents, new UTF8Encoding(filterIndex != 3));
        }

        private static string CsvCell(string value)
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }

    private sealed class SongSearchPage
    {
        internal SongRow[] Results { get; set; }
        internal bool HasMore { get; set; }
    }

    private static SongSearchPage SearchOdsluchaneSongs(string query, int page)
    {
        using (var client = new PlaylistClient())
        {
            const string origin = "https://www.odsluchane.eu";
            string url = origin + "/wyszukaj.php?q=" + Uri.EscapeDataString(query) +
                "&page=" + page.ToString(CultureInfo.InvariantCulture);
            string html = client.DownloadString(url);
            const string pattern = @"<a\s+href=""(?:https://www\.odsluchane\.eu)?(?<link>/utwor/\d+/[^""<>\s]+)""\s+class=""title-link""[^>]*>(?<title>.*?)</a>";
            var results = Regex.Matches(html, pattern, RegexOptions.Singleline | RegexOptions.IgnoreCase).Cast<Match>()
                .Select(match => new SongRow(null, PlainText(match.Groups["title"].Value),
                    origin + WebUtility.HtmlDecode(match.Groups["link"].Value)))
                .Where(song => song.ToString().Length > 0).ToArray();
            if (results.Length == 0 && !html.Contains("Brak wyników"))
                throw new FormatException("Unexpected song search response.");

            return new SongSearchPage
            {
                Results = results,
                HasMore = HasNextOdsluchanePage(html)
            };
        }
    }

    private static bool HasNextOdsluchanePage(string html)
    {
        const string pattern = @"<a\b(?=[^>]*\shref\s*=)(?![^>]*\sdisabled(?:\s|=|>))[^>]*\sclass=""[^""]*\bpagination-next\b[^""]*""";
        return Regex.IsMatch(html, pattern, RegexOptions.IgnoreCase);
    }

    private sealed class SongHistoryPage
    {
        internal string[] Emissions { get; set; }
        internal bool HasMore { get; set; }
    }

    private static SongHistoryPage LoadSongHistory(string historyUrl, int page)
    {
        using (var client = new PlaylistClient())
        {
            var url = new UriBuilder(historyUrl);
            if (page > 1)
                url.Query = "page=" + page.ToString(CultureInfo.InvariantCulture);
            string html = client.DownloadString(url.Uri);
            Match table = Regex.Match(html,
                @"<th\b[^>]*>\s*Data / Godzina\s*</th>\s*<th\b[^>]*>\s*Stacja\s*</th>\s*</tr>\s*</thead>\s*<tbody\b[^>]*>(?<body>.*?)</tbody>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (!table.Success)
                throw new FormatException("Unexpected song history response.");

            const string rowPattern = @"<tr\b[^>]*>\s*<td\b[^>]*>\s*(?:(?<date>\d{2}-\d{2}-\d{4})\s*</td>|(?<time>\d{1,2}:\d{2}(?::\d{2})?)\s*</td>\s*<td\b[^>]*>(?<station>.*?)</td>)\s*</tr>";
            var emissions = new List<string>();
            string date = null;
            foreach (Match row in Regex.Matches(table.Groups["body"].Value, rowPattern, RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                if (row.Groups["date"].Success)
                {
                    date = row.Groups["date"].Value.Replace('-', '.');
                    continue;
                }

                string station = PlainText(row.Groups["station"].Value);
                if (date != null && station.Length > 0)
                    emissions.Add(date + ", " + row.Groups["time"].Value + ", " + station);
            }
            if (emissions.Count == 0 && !table.Groups["body"].Value.Contains("Brak"))
                throw new FormatException("Song history has no recognizable entries.");

            return new SongHistoryPage { Emissions = emissions.ToArray(), HasMore = HasNextOdsluchanePage(html) };
        }
    }

    private static SongRow[] LoadStation(Station station, DateTime date, int? hour, PlaylistLog log)
    {
        if (station.BoxPath != null)
            return LoadBoxPlaylist(station, date, hour, log);

        if (hour.HasValue)
            return LoadOdsluchaneRange(station, date, hour.Value, hour.Value + 1, log);

        // The site's search form accepts shorter ranges. Eight hours divides the day without overlap.
        var day = new List<SongRow>();
        for (int start = 0; start < 24; start += 8)
            day.AddRange(LoadOdsluchaneRange(station, date, start, start + 8, log));
        return day.ToArray();
    }

    private static SongRow[] LoadOdsluchaneRange(Station station, DateTime date, int startHour, int endHour, PlaylistLog log)
    {

        string url = string.Format(CultureInfo.InvariantCulture,
            "https://www.odsluchane.eu/szukaj.php?r={0}&date={1:dd-MM-yyyy}&time_from={2}&time_to={3}",
            station.id, date, startHour, endHour % 24);
        using (var client = new PlaylistClient())
        {
            string page = log.Download(client, url, "odSluchane.eu playlist");
            if (!page.Contains("<selektor") || !page.Contains("date-default="))
                throw new FormatException("Unexpected playlist page.");

            const string pattern = @"<tr\b[^>]*>\s*<td\b[^>]*>\s*(?<time>\d{1,2}:\d{2}(?::\d{2})?)\s*</td>\s*<td\b[^>]*>\s*<a\b[^>]*class=""title-link""[^>]*>(?<title>.*?)</a>";
            SongRow[] rows = ParseRows(page, pattern, startHour, endHour, newestFirst: false);
            if (rows.Length == 0 && !page.Contains("Brak wyników") && !Regex.IsMatch(page, pattern, RegexOptions.Singleline | RegexOptions.IgnoreCase))
                throw new FormatException("Playlist response has neither track rows nor a no-results message.");
            return rows;
        }
    }

    private const string BoxOrigin = "https://onlineradiobox.com";
    private const string StationPath = @"/[a-z]{2}/[a-z0-9._-]+/";

    private static string PlainText(string html)
    {
        return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")), @"\s+", " ").Trim();
    }

    private sealed class BoxCatalogEntry
    {
        public string name { get; set; }
        public string path { get; set; }
    }

    private static Station[] LoadBoxCatalog()
    {
        using (var stream = typeof(RadioPlaylistChecker).Assembly.GetManifestResourceStream("BoxStations.json"))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            var entries = new JavaScriptSerializer().Deserialize<BoxCatalogEntry[]>(reader.ReadToEnd());
            return entries.Select(entry => BoxStation(entry.name, entry.path)).ToArray();
        }
    }

    private static Station BoxStation(string name, string path)
    {
        return new Station { name = name + " [" + path.Substring(1, 2).ToUpperInvariant() + "]", BoxPath = path };
    }

    private static Station[] SearchBox(string query)
    {
        using (var client = new PlaylistClient())
        {
            Uri uri;
            if (Uri.TryCreate(query, UriKind.Absolute, out uri) &&
                (uri.Host == "onlineradiobox.com" || uri.Host == "www.onlineradiobox.com"))
            {
                Match path = Regex.Match(uri.AbsolutePath, "^(" + StationPath + ")(?:playlist/(?:[1-6]/?)?)?$");
                if (!path.Success)
                    return new Station[0];

                string stationPath = path.Groups[1].Value;
                string page = client.DownloadString(BoxOrigin + stationPath + "?lang=pl");
                Match name = Regex.Match(page, @"<meta\s+property=""og:title""\s+content=""([^""]+)""", RegexOptions.IgnoreCase);
                string title = name.Success ? PlainText(name.Groups[1].Value) : stationPath.Trim('/');
                return new[] { BoxStation(title, stationPath) };
            }

            string html = client.DownloadString(BoxOrigin + "/search?lang=pl&q=" + Uri.EscapeDataString(query));
            return ReadBoxStations(html);
        }
    }

    private static Station[] ReadBoxStations(string html)
    {
        const string start = @"<figure class=""stations__station__title"">";
        string pattern = Regex.Escape(start) + @"\s*<a\s+href=""(?<path>" + StationPath +
            @")""[^>]*>\s*<img\b[^>]*>\s*<figcaption[^>]*>(?<name>.*?)</figcaption>";
        return Regex.Matches(html, pattern, RegexOptions.Singleline | RegexOptions.IgnoreCase)
            .Cast<Match>()
            .Select(match => BoxStation(PlainText(match.Groups["name"].Value), match.Groups["path"].Value))
            .GroupBy(station => station.BoxPath).Select(group => group.First()).ToArray();
    }

    private sealed class BoxCatalogPage
    {
        internal Station[] Stations { get; set; }
        internal int PageCount { get; set; }
    }

    private static BoxCatalogPage LoadBoxCountryPage(string country, int page)
    {
        using (var client = new PlaylistClient())
        {
            string url = BoxOrigin + "/" + country + "/?lang=pl&p=" + page.ToString(CultureInfo.InvariantCulture);
            string html = client.DownloadString(url);
            Station[] found = ReadBoxStations(html);
            if (found.Length == 0)
                throw new FormatException("Online Radio Box country catalog unavailable.");

            Match navigation = Regex.Match(html, @"<dl class=""pagination""[^>]*>(.*?)</dl>", RegexOptions.Singleline);
            int lastPage = Regex.Matches(navigation.Groups[1].Value, @"(?:&amp;|&)p=(\d+)")
                .Cast<Match>().Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
                .DefaultIfEmpty(page).Max();
            return new BoxCatalogPage { Stations = found, PageCount = Math.Max(lastPage, page) + 1 };
        }
    }


    private const string BoxSchedulePattern = @"<ul class=""playlist__schedule""[^>]*>(.*?)</ul>";
    private const string ActiveBoxDate = @"class=""active""[^>]*>\s*<span>\s*<b>[^<]*</b>\s*";

    private static DateTime ReadBoxLatestDate(Station station)
    {
        using (var client = new PlaylistClient())
        {
            string page = client.DownloadString(BoxOrigin + station.BoxPath + "playlist/?lang=pl");
            Match schedule = Regex.Match(page, BoxSchedulePattern, RegexOptions.Singleline);
            Match day = Regex.Match(schedule.Groups[1].Value, ActiveBoxDate + @"(?<date>\d{2}\.\d{2})\s*</span>");
            if (!day.Success)
                throw new FormatException("Online Radio Box calendar unavailable.");

            DateTime reference = DateTime.UtcNow.Date;
            string date = day.Groups["date"].Value;
            for (int offset = -2; offset <= 2; offset++)
            {
                DateTime candidate = reference.AddDays(offset);
                if (candidate.ToString("dd.MM", CultureInfo.InvariantCulture) == date)
                    return candidate;
            }
            throw new FormatException("Online Radio Box calendar date unavailable.");
        }
    }

    private static SongRow[] LoadBoxPlaylist(Station station, DateTime date, int? hour, PlaylistLog log)
    {
        using (var client = new PlaylistClient())
        {
            string url = BoxOrigin + station.BoxPath + "playlist/";
            string page = log.Download(client, url + "?lang=pl", "Online Radio Box calendar");
            Match schedule = Regex.Match(page, BoxSchedulePattern, RegexOptions.Singleline);
            const string dayPattern = @"<li(?<attributes>[^>]*)>\s*<(?:a href=""(?<link>[1-6])""[^>]*|span)>\s*<b>[^<]*</b>\s*(?<date>\d{2}\.\d{2})";
            string requested = date.ToString("dd.MM", CultureInfo.InvariantCulture);
            Match selected = Regex.Matches(schedule.Groups[1].Value, dayPattern).Cast<Match>()
                .FirstOrDefault(day => day.Groups["date"].Value == requested);
            log.Add("Calendar found: " + schedule.Success + "; requested day found: " + (selected != null));
            if (selected == null)
                throw new FormatException("Date not available in Online Radio Box.");

            string offset = selected.Groups["link"].Value;
            if (offset.Length > 0)
            {
                page = log.Download(client, url + offset + "?lang=pl", "Online Radio Box playlist");
                string activeDay = ActiveBoxDate + Regex.Escape(requested) + @"\s*</span>";
                if (!Regex.IsMatch(page, activeDay))
                    throw new FormatException("Online Radio Box returned a different date.");
            }

            const string pattern = @"<span class=""time--schedule"">(?<time>\d{1,2}:\d{2}(?::\d{2})?)</span>\s*</td>\s*<td class=""track_history_item""[^>]*>(?<title>.*?)</td>";
            return ParseRows(page, pattern, hour ?? 0, hour.HasValue ? hour.Value + 1 : 24, newestFirst: true);
        }
    }

    private static SongRow[] ParseRows(string page, string pattern, int startHour, int endHour, bool newestFirst)
    {
        var matches = Regex.Matches(page, pattern, RegexOptions.Singleline | RegexOptions.IgnoreCase).Cast<Match>();
        var rows = new List<SongRow>();
        foreach (Match match in newestFirst ? matches.Reverse() : matches)
        {
            string time = match.Groups["time"].Value;
            int hour = int.Parse(time.Substring(0, time.IndexOf(':')), CultureInfo.InvariantCulture);
            if (hour < startHour || hour >= endHour)
                continue;

            string title = PlainText(match.Groups["title"].Value);
            if (title.Length > 0)
                rows.Add(new SongRow(time.StartsWith("0", StringComparison.Ordinal) ? time.Substring(1) : time, title));
        }
        return rows.OrderBy(row => TimeSpan.Parse(row.Time, CultureInfo.InvariantCulture)).ToArray();
    }

    private sealed class PlaylistLog
    {
        private readonly StringBuilder lines = new StringBuilder();

        internal PlaylistLog(Station station, DateTime date, int? hour)
        {
            Add("Radio Playlist Checker " + typeof(RadioPlaylistChecker).Assembly.GetName().Version);
            Add("UTC: " + DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            Add("OS: " + Environment.OSVersion.VersionString + "; CLR: " + Environment.Version);
            Add("TLS settings: " + ServicePointManager.SecurityProtocol);
            Add("Source: " + (station.BoxPath == null ? "odSluchane.eu" : "Online Radio Box"));
            Add("Station: " + station.ToString().Replace("\r", " ").Replace("\n", " "));
            string range = hour.HasValue ? hour.Value.ToString("00", CultureInfo.InvariantCulture) + ":00" : "whole day";
            Add(string.Format(CultureInfo.InvariantCulture, "Requested date and hour: {0:yyyy-MM-dd} {1}", date, range));
        }

        internal void Add(string line)
        {
            lines.AppendLine(line);
        }

        internal string Download(PlaylistClient client, string url, string stage)
        {
            Add(stage + ": " + url);
            string page = client.DownloadString(url);
            Add("Response: " + page.Length + " characters; Content-Type: " + client.ResponseHeaders[HttpResponseHeader.ContentType]);
            return page;
        }

        internal void RecordFailure(Exception error)
        {
            var webError = error as WebException;
            if (webError != null)
            {
                Add("Network status: " + webError.Status);
                using (var response = webError.Response)
                {
                    var http = response as HttpWebResponse;
                    if (http != null)
                        Add("HTTP status: " + (int)http.StatusCode + " (" + http.StatusCode + ")");
                }
            }
            else if (error is FormatException)
            {
                Add("Format error: " + error.Message);
            }

            for (Exception cause = error; cause != null; cause = cause.InnerException)
            {
                Add("Exception: " + cause.GetType().FullName + "; HRESULT: 0x" + cause.HResult.ToString("X8"));
                var socket = cause as System.Net.Sockets.SocketException;
                if (socket != null)
                    Add("Socket status: " + socket.SocketErrorCode);
                else
                {
                    var nativeError = cause as System.ComponentModel.Win32Exception;
                    if (nativeError != null)
                        Add("Windows network error: 0x" + nativeError.NativeErrorCode.ToString("X8"));
                }
            }
        }

        internal void Save(string path)
        {
            File.WriteAllText(path, lines.ToString(), new UTF8Encoding(true));
        }
    }

    private sealed class PlaylistClient : WebClient
    {
        private readonly int timeout;

        internal PlaylistClient() : this(12000)
        {
        }

        internal PlaylistClient(int timeout)
        {
            this.timeout = timeout;
            Encoding = Encoding.UTF8;
            Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
        }

        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest request = base.GetWebRequest(address);
            request.Timeout = timeout;
            ((HttpWebRequest)request).ReadWriteTimeout = timeout;
            return request;
        }
    }

    private sealed class PlaylistWindow : Form
    {
        private readonly TabControl sources = new TabControl();
        private readonly ComboBox stations = new ComboBox();
        private readonly TextBox stationQuery = new TextBox();
        private readonly TextBox songQuery = new TextBox();
        private readonly Button songFind = new Button { Text = "Szukaj utworu (Alt+W)", AutoSize = true, Margin = new Padding(0, 24, 0, 0) };
        private readonly Button songMore = new Button { Text = "Więcej wyników", AutoSize = true, Visible = false };
        private string activeSongQuery;
        private int nextSongPage;
        private int songSearchGeneration;
        private bool searchingSongs;
        private readonly Station[] odsluchaneCatalog = LoadStations();
        private readonly ComboBox boxCountries = new ComboBox { DisplayMember = "Value" };
        private readonly ComboBox boxStations = new ComboBox();
        private readonly Label boxCatalogStatus = new Label { AutoSize = true, Margin = new Padding(0, 5, 8, 0) };
        private readonly Button boxCatalogRetry = new Button { Text = "Wznów pobieranie", AutoSize = true, Visible = false };
        private readonly Station[] boxCatalog = LoadBoxCatalog();
        private readonly HashSet<string> boxPaths = new HashSet<string>(StringComparer.Ordinal);
        private Station[] boxSearchResults = new Station[0];
        private int boxCatalogGeneration;
        private readonly TextBox boxQuery = new TextBox();
        private readonly Button boxFind = new Button();
        private bool searchingBox;
        private Station pendingBoxCalendar;
        private int selectedSourceIndex;

        private bool IsBox { get { return sources.SelectedIndex == 1; } }
        private bool IsSongSearch { get { return sources.SelectedIndex == 2; } }
        private bool IsSettings { get { return sources.SelectedIndex == 3; } }
        private Station SelectedStation
        {
            get { return IsSongSearch || IsSettings ? null : (Station)(IsBox ? boxStations.SelectedItem : stations.SelectedItem); }
        }
        private static readonly DateTime ArchiveStart = new DateTime(2008, 1, 1);
        private readonly ComboBox archiveDates = new ComboBox
        {
            FormattingEnabled = true, FormatString = "dd.MM.yyyy", FormatInfo = Polish, MaxDropDownItems = 16
        };
        private readonly DateTimePicker datePicker = new DateTimePicker();
        private Control archiveDateFilter;
        private Control boxDateFilter;

        private DateTime SelectedDate
        {
            get { return IsBox ? datePicker.Value.Date : (DateTime)archiveDates.SelectedItem; }
        }
        private readonly ComboBox hours = new ComboBox();
        private readonly Button choose = new Button();
        private readonly Label status = new Label();
        private readonly ListBox playlist = new ListBox();
        private readonly Button playYouTube = new Button { Text = "Odsłuchaj w YouTube", AutoSize = true, Enabled = false };
        private readonly Button playSpotify = new Button { Text = "Odsłuchaj w Spotify", AutoSize = true, Enabled = false };
        private readonly Button savePlaylist = new Button { Text = "Zapisz playlistę do pliku (Ctrl+S)", AutoSize = true, Enabled = false };
        private readonly CheckBox directYouTube = new CheckBox
        {
            Text = "Próbuj otworzyć bezpośredni link do utworu zamiast wyników wyszukiwania",
            AutoSize = true
        };
        private bool openingYouTube;
        private PlaylistExport displayedPlaylist;

        private static string SettingsPath
        {
            get { return Path.Combine(Application.StartupPath, "settings.ini"); }
        }

        internal PlaylistWindow()
        {
            Text = "Radio Playlist Checker";
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(740, 520);
            MinimumSize = new Size(610, 385);
            BackColor = Color.White;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), RowCount = 4, ColumnCount = 1 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 210));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            sources.Dock = DockStyle.Fill;
            var odsluchane = AddSource("odSluchane.eu");
            var box = AddSource("Online Radio Box");
            var songs = AddSource("Wyszukiwarka utworów (Odsluchane.eu)");
            var settings = AddSource("Ustawienia");
            directYouTube.Margin = new Padding(0, 8, 0, 0);
            settings.Controls.Add(directYouTube);
            LoadSettings();
            directYouTube.CheckedChanged += delegate { SaveSettings(); };

            var songSearch = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            AddFilter(songSearch, "Tytuł lub wykonawca utworu (Alt+F)", songQuery, 390);
            songSearch.Controls.Add(songFind);
            songFind.Click += delegate { FindSongs(songQuery.Text.Trim(), 1); };
            songQuery.Enter += delegate { AcceptButton = songFind; };
            songQuery.Leave += delegate { AcceptButton = IsSongSearch ? null : choose; };
            songQuery.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyData == Keys.Enter && !searchingSongs)
                {
                    args.SuppressKeyPress = true;
                    FindSongs(songQuery.Text.Trim(), 1);
                }
            };
            songs.Controls.Add(songSearch);
            AddFilter(odsluchane, "Szukaj stacji po nazwie (Alt+F)", stationQuery, 410);
            AddFilter(odsluchane, "Wybierz stację", stations, 410);
            stations.MaxDropDownItems = 16;
            stations.AutoCompleteSource = AutoCompleteSource.ListItems;
            stations.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            stations.Items.AddRange(odsluchaneCatalog);
            stations.SelectedItem = odsluchaneCatalog.First(station => station.id == 3);

            var boxSelection = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            AddFilter(boxSelection, "Wybierz kraj", boxCountries, 165);
            AddFilter(boxSelection, "Wybierz stację", boxStations, 365);
            boxStations.MaxDropDownItems = 16;

            Dictionary<string, string> countries;
            using (var stream = typeof(RadioPlaylistChecker).Assembly.GetManifestResourceStream("BoxCountries.json"))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                countries = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(reader.ReadToEnd());

            boxCountries.Items.AddRange(countries.OrderBy(item => item.Value, StringComparer.Create(Polish, true))
                .Cast<object>().ToArray());
            boxCountries.SelectedItem = new KeyValuePair<string, string>("pl", countries["pl"]);
            boxCountries.AutoCompleteSource = AutoCompleteSource.ListItems;
            boxCountries.AutoCompleteMode = AutoCompleteMode.SuggestAppend;

            var search = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            box.Controls.Add(search);
            AddFilter(search, "Nazwa lub adres stacji Online Radio Box (Alt+F)", boxQuery, 400);
            boxFind.Text = "Szukaj";
            boxFind.AutoSize = true;
            boxFind.Margin = new Padding(0, 24, 0, 0);
            boxFind.Click += FindBoxStations;
            boxQuery.Enter += delegate { AcceptButton = boxFind; };
            boxQuery.Leave += delegate { AcceptButton = choose; };
            boxQuery.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyData == Keys.Enter && !searchingBox)
                {
                    args.SuppressKeyPress = true;
                    FindBoxStations(sender, args);
                }
            };
            search.Controls.Add(boxFind);
            box.Controls.Add(boxSelection);
            var progress = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            progress.Controls.Add(boxCatalogStatus);
            progress.Controls.Add(boxCatalogRetry);
            boxCatalogRetry.Click += delegate
            {
                var country = (KeyValuePair<string, string>)boxCountries.SelectedItem;
                boxCatalogRetry.Visible = false;
                boxCatalogStatus.Text = "Pobieranie kolejnych stacji…";
                LoadBoxCountryInBackground(country.Key, boxCatalogGeneration, (int)boxCatalogRetry.Tag);
            };
            box.Controls.Add(progress);
            layout.Controls.Add(sources, 0, 0);

            var filters = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 0, 0, 10) };
            datePicker.Format = DateTimePickerFormat.Custom;
            datePicker.CustomFormat = "dd.MM.yyyy";
            archiveDateFilter = AddFilter(filters, "Wybierz datę", archiveDates, 145);
            boxDateFilter = AddFilter(filters, "Wybierz datę", datePicker, 145);
            boxDateFilter.Visible = false;
            AddFilter(filters, "Wybierz godzinę", hours, 135);
            choose.Text = "Wybierz (Alt+W)";
            choose.AutoSize = true;
            choose.MinimumSize = new Size(95, 29);
            choose.Margin = new Padding(4, 24, 0, 0);
            choose.Click += LoadSelected;
            filters.Controls.Add(choose);
            AcceptButton = choose;
            layout.Controls.Add(filters, 0, 1);

            playlist.Dock = DockStyle.Fill;
            playlist.IntegralHeight = false;
            playlist.HorizontalScrollbar = true;
            playlist.AccessibleName = "Playlista";
            playlist.PreviewKeyDown += delegate(object sender, PreviewKeyDownEventArgs args)
            {
                if (args.KeyCode == Keys.Left || args.KeyCode == Keys.Right)
                    args.IsInputKey = true;
                if (args.KeyCode == Keys.Enter && SelectedSongHistory != null)
                    args.IsInputKey = true;
            };
            playlist.KeyDown += NavigatePlaylist;
            playlist.MouseDown += SelectContextRow;
            playlist.SelectedIndexChanged += delegate
            {
                UpdatePlaybackButtons();
            };

            var menu = new ContextMenuStrip();
            var copy = new ToolStripMenuItem("Kopiuj", null, CopySong);
            var menuYouTube = new ToolStripMenuItem(playYouTube.Text, null,
                delegate { OpenPlayback(true); });
            var menuSpotify = new ToolStripMenuItem(playSpotify.Text, null,
                delegate { OpenPlayback(false); });
            var copyYouTube = new ToolStripMenuItem("Skopiuj bezpośredni link do Youtube", null,
                CopyDirectYouTubeLink);
            menu.Items.AddRange(new ToolStripItem[] { copy, menuYouTube, menuSpotify, copyYouTube });
            menu.Opening += delegate
            {
                bool songSelected = playlist.SelectedItem is SongRow;
                copy.Enabled = menuSpotify.Enabled = songSelected;
                menuYouTube.Enabled = copyYouTube.Enabled = songSelected && !openingYouTube;
            };
            playlist.ContextMenuStrip = menu;
            Disposed += delegate { menu.Dispose(); };

            layout.Controls.Add(playlist, 0, 2);

            status.AutoSize = true;
            status.Padding = new Padding(0, 8, 0, 0);
            status.Text = "Wybierz stację, datę i godzinę.";
            var footer = new FlowLayoutPanel
            {
                AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false
            };
            var playback = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            playback.Controls.Add(playYouTube);
            playback.Controls.Add(playSpotify);
            playback.Controls.Add(songMore);
            playback.Controls.Add(savePlaylist);
            savePlaylist.Click += SaveDisplayedPlaylist;
            songMore.Click += delegate { FindSongs(activeSongQuery, nextSongPage); };
            playYouTube.Click += delegate { OpenPlayback(true); };
            playSpotify.Click += delegate { OpenPlayback(false); };
            playYouTube.PreviewKeyDown += PreviewPlaybackKey;
            playSpotify.PreviewKeyDown += PreviewPlaybackKey;
            playYouTube.KeyDown += NavigatePlayback;
            playSpotify.KeyDown += NavigatePlayback;
            footer.Controls.Add(playback);
            footer.Controls.Add(status);
            layout.Controls.Add(footer, 0, 3);

            datePicker.ValueChanged += delegate { if (IsBox) UpdateHours(); };
            archiveDates.SelectedIndexChanged += delegate { if (!IsBox) UpdateHours(); };
            archiveDates.KeyDown += NavigateArchiveDate;
            UpdateDateRange();
            Activated += delegate
            {
                if (sources.Enabled)
                {
                    UpdateDateRange();
                    RefreshBoxCalendar();
                }
            };
            sources.SelectedIndexChanged += delegate
            {
                if (IsSettings)
                {
                    filters.Visible = playlist.Visible = footer.Visible = false;
                    layout.SetRowSpan(sources, 4);
                    UpdateChoose();
                    return;
                }

                layout.SetRowSpan(sources, 1);
                playlist.Visible = footer.Visible = true;
                filters.Visible = !IsSongSearch;
                archiveDateFilter.Visible = !IsBox && !IsSongSearch;
                boxDateFilter.Visible = IsBox;
                playlist.AccessibleName = IsSongSearch ? "Wyniki wyszukiwania" : "Playlista";
                if (sources.SelectedIndex == selectedSourceIndex)
                {
                    UpdateChoose();
                    return;
                }

                selectedSourceIndex = sources.SelectedIndex;
                songSearchGeneration++;
                searchingSongs = false;
                ClearDisplayedPlaylist();
                songMore.Hide();
                if (IsSongSearch)
                {
                    UpdateChoose();
                    status.Text = "Wpisz tytuł lub wykonawcę utworu.";
                    return;
                }
                UpdateDateRange();
                UpdateChoose();
                status.Text = IsBox ? "Wybierz lub wyszukaj stację. Archiwum z ostatnich 7 dni, czas stacji." :
                    "Wybierz stację, datę i godzinę.";
                if (IsBox && boxCatalogGeneration == 0)
                    SelectBoxCountry();
                RefreshBoxCalendar();
            };
            boxCountries.SelectionChangeCommitted += delegate { SelectBoxCountry(); };
            stationQuery.TextChanged += delegate { FilterOdsluchaneStations(); };
            stations.SelectedIndexChanged += delegate { UpdateChoose(); };
            boxStations.SelectedIndexChanged += delegate
            {
                if (IsBox)
                {
                    UpdateDateRange();
                    RefreshBoxCalendar();
                    UpdateChoose();
                }
            };
        }

        private void LoadSettings()
        {
            if (!File.Exists(SettingsPath))
                return;

            try
            {
                foreach (string line in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                {
                    string[] setting = line.Split(new[] { '=' }, 2);
                    bool enabled;
                    if (setting.Length == 2 && setting[0].Trim().Equals("DirectYouTube",
                        StringComparison.OrdinalIgnoreCase) && bool.TryParse(setting[1].Trim(), out enabled))
                    {
                        directYouTube.Checked = enabled;
                        return;
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private void SaveSettings()
        {
            try
            {
                string contents = "[Settings]" + Environment.NewLine +
                    "DirectYouTube=" + directYouTube.Checked + Environment.NewLine;
                File.WriteAllText(SettingsPath, contents, new UTF8Encoding(true));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private FlowLayoutPanel AddSource(string title)
        {
            var tab = new TabPage(title);
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Padding = new Padding(6)
            };
            tab.Controls.Add(panel);
            sources.TabPages.Add(tab);
            return panel;
        }

        private void FilterOdsluchaneStations()
        {
            string query = stationQuery.Text.Trim();
            var selected = (Station)stations.SelectedItem;
            Station[] matches = query.Length == 0 ? odsluchaneCatalog : odsluchaneCatalog
                .Where(station => Polish.CompareInfo.IndexOf(station.name, query,
                    CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToArray();

            stations.BeginUpdate();
            stations.Items.Clear();
            stations.Items.AddRange(matches);
            if (matches.Length > 0)
                stations.SelectedItem = matches.Contains(selected) ? selected : matches[0];
            stations.EndUpdate();

            UpdateChoose();
            status.Text = matches.Length == 0 ? "Brak stacji pasujących do wyszukiwania." :
                "Pasujące stacje: " + matches.Length;
        }

        private void UpdateChoose()
        {
            if (IsSongSearch || IsSettings)
            {
                choose.Enabled = false;
                AcceptButton = IsSongSearch && songQuery.Focused ? songFind : null;
                return;
            }

            choose.Enabled = sources.Enabled && SelectedStation != null &&
                (IsBox ? !searchingBox && pendingBoxCalendar != SelectedStation : !searchingSongs);
            AcceptButton = songQuery.Focused ? songFind : (boxQuery.Focused ? boxFind : choose);
        }

        private async void FindSongs(string query, int page)
        {
            if (searchingSongs || !IsSongSearch || !sources.Enabled)
                return;

            if (query.Length < 2)
            {
                status.Text = "Wpisz co najmniej dwa znaki tytułu lub wykonawcy.";
                songQuery.Focus();
                return;
            }

            searchingSongs = true;
            int generation = songSearchGeneration;
            UpdateChoose();
            if (page == 1)
            {
                ClearDisplayedPlaylist();
                songMore.Hide();
            }
            status.Text = "Szukanie utworów…";
            bool focusPlaylist = false;
            try
            {
                SongSearchPage result = await Task.Run(() => SearchOdsluchaneSongs(query, page));
                if (IsDisposed || generation != songSearchGeneration)
                    return;
                int previousCount = playlist.Items.Count;
                playlist.Items.AddRange(result.Results);
                activeSongQuery = query;
                nextSongPage = page + 1;
                status.Text = playlist.Items.Count == 0 ? "Nie znaleziono utworów." :
                    "Znalezione utwory: " + playlist.Items.Count + "   •   Enter pokazuje historię emisji, Esc zamyka historię.";
                if (result.Results.Length > 0)
                {
                    if (page > 1)
                        playlist.SelectedIndex = previousCount;
                    focusPlaylist = songQuery.Focused || songFind.Focused || songMore.Focused;
                }
                songMore.Visible = result.HasMore;
            }
            catch (Exception error)
            {
                if (!(error is WebException || error is FormatException))
                    throw;
                if (!IsDisposed && generation == songSearchGeneration)
                    status.Text = "Nie udało się pobrać wyników wyszukiwania utworów.";
            }
            finally
            {
                if (!IsDisposed && generation == songSearchGeneration)
                {
                    searchingSongs = false;
                    UpdateChoose();
                }
            }
            if (focusPlaylist && !IsDisposed && generation == songSearchGeneration)
                playlist.Focus();
        }

        private async void FindBoxStations(object sender, EventArgs args)
        {
            string query = boxQuery.Text.Trim();
            if (query.Length == 0)
            {
                status.Text = "Wpisz nazwę lub adres stacji.";
                boxQuery.Focus();
                return;
            }

            searchingBox = true;
            boxFind.Enabled = false;

            ClearDisplayedPlaylist();
            UpdateChoose();
            status.Text = "Szukanie stacji…";
            int generation = boxCatalogGeneration;
            try
            {
                Station[] results = await Task.Run(() => SearchBox(query));
                if (IsDisposed || !IsBox || generation != boxCatalogGeneration)
                    return;
                if (results.Length > 0)
                {
                    boxSearchResults = results;
                    var searchResults = new KeyValuePair<string, string>("", "Wyniki wyszukiwania");
                    if (!boxCountries.Items.Contains(searchResults))
                        boxCountries.Items.Insert(0, searchResults);
                    boxCountries.SelectedItem = searchResults;
                    SelectBoxCountry();
                }
                if (IsBox)
                {
                    status.Text = results.Length == 0 ? "Brak wyników. Wpisz inną nazwę lub wklej adres stacji." :
                        "Wyniki: " + results.Length + "   •   Godziny według czasu stacji.";
                    if (results.Length > 0)
                        boxStations.Focus();
                }
            }
            catch (WebException)
            {
                if (IsBox)
                    status.Text = "Nie udało się pobrać wyników z Online Radio Box.";
            }
            finally
            {
                searchingBox = false;
                boxFind.Enabled = true;
                UpdateChoose();
            }
        }

        private void SelectBoxCountry()
        {
            int generation = ++boxCatalogGeneration;
            var country = (KeyValuePair<string, string>)boxCountries.SelectedItem;
            boxCatalogRetry.Visible = false;
            boxStations.Items.Clear();
            boxPaths.Clear();
            ClearDisplayedPlaylist();
            status.Text = "Wybierz stację, datę i godzinę.";
            UpdateChoose();

            if (country.Key.Length == 0)
            {
                AddBoxStations(boxSearchResults);
                boxCatalogStatus.Text = "Stacje znalezione: " + boxPaths.Count;
                return;
            }

            boxCatalogStatus.Text = "Pobieranie stacji…";
            AddBoxStations(boxCatalog.Where(station => station.BoxPath.StartsWith(
                "/" + country.Key + "/", StringComparison.Ordinal)));
            LoadBoxCountryInBackground(country.Key, generation, 0);
        }

        private void AddBoxStations(IEnumerable<Station> found)
        {
            bool chooseFirst = boxStations.SelectedIndex < 0;
            boxStations.Items.AddRange(found.Where(station => boxPaths.Add(station.BoxPath)).Cast<object>().ToArray());
            if (chooseFirst && boxStations.Items.Count > 0)
                boxStations.SelectedIndex = 0;
        }

        private async void LoadBoxCountryInBackground(string country, int generation, int page)
        {
            try
            {
                while (!IsDisposed && generation == boxCatalogGeneration)
                {
                    BoxCatalogPage loaded = await Task.Run(() => LoadBoxCountryPage(country, page));
                    while (!IsDisposed && generation == boxCatalogGeneration && boxStations.DroppedDown)
                        await Task.Delay(150);
                    if (IsDisposed || generation != boxCatalogGeneration)
                        return;

                    AddBoxStations(loaded.Stations);
                    page++;
                    if (page >= loaded.PageCount)
                    {
                        boxCatalogStatus.Text = "Stacje w katalogu: " + boxPaths.Count;
                        return;
                    }

                    boxCatalogStatus.Text = "Pobrano " + boxPaths.Count + " stacji • strona " + page + " z " + loaded.PageCount;
                    await Task.Delay(500);
                }
            }
            catch (Exception error)
            {
                if (!(error is WebException || error is FormatException))
                    throw;
                if (!IsDisposed && generation == boxCatalogGeneration)
                {
                    boxCatalogStatus.Text = "Pobrano " + boxPaths.Count + " stacji. Dalsze wczytywanie przerwane.";
                    boxCatalogRetry.Tag = page;
                    boxCatalogRetry.Visible = true;
                }
            }
        }


        private static Control AddFilter(FlowLayoutPanel filters, string caption, Control input, int width)
        {
            var group = new FlowLayoutPanel
            {
                AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                Margin = new Padding(0, 0, 12, 0)
            };
            group.Controls.Add(new Label { Text = caption, AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
            var combo = input as ComboBox;
            if (combo != null)
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
            input.AccessibleName = caption;
            input.Width = width;
            input.Margin = Padding.Empty;
            group.Controls.Add(input);
            filters.Controls.Add(group);
            return group;
        }

        private void NavigatePlaylist(object sender, KeyEventArgs args)
        {
            if (args.KeyData == Keys.Enter && SelectedSongHistory != null)
            {
                args.SuppressKeyPress = true;
                ShowSongHistory((SongRow)playlist.SelectedItem);
                return;
            }

            if (args.KeyCode == Keys.Left || args.KeyCode == Keys.Right)
            {
                args.SuppressKeyPress = true;
                if (args.KeyData == Keys.Right && playYouTube.Enabled)
                    playYouTube.Focus();
                return;
            }

            if (args.KeyData != Keys.Down || playlist.SelectedIndex >= 0 || playlist.Items.Count == 0)
                return;

            playlist.SelectedIndex = 0;
            args.SuppressKeyPress = true;
        }

        private static void PreviewPlaybackKey(object sender, PreviewKeyDownEventArgs args)
        {
            if (args.KeyData == Keys.Left || args.KeyData == Keys.Right ||
                args.KeyData == Keys.Escape || args.KeyData == Keys.Enter)
                args.IsInputKey = true;
        }

        private void UpdatePlaybackButtons()
        {
            bool songSelected = playlist.SelectedItem is SongRow;
            playYouTube.Enabled = songSelected;
            playSpotify.Enabled = songSelected;
        }

        private void NavigatePlayback(object sender, KeyEventArgs args)
        {
            switch (args.KeyData)
            {
                case Keys.Left:
                    if (sender == playSpotify)
                        playYouTube.Focus();
                    else
                        playlist.Focus();
                    break;
                case Keys.Right:
                    if (sender == playYouTube)
                        playSpotify.Focus();
                    break;
                case Keys.Escape:
                    playlist.Focus();
                    break;
                case Keys.Enter:
                    ((Button)sender).PerformClick();
                    break;
                default:
                    return;
            }
            args.SuppressKeyPress = true;
        }

        private static string PlaybackSearchUrl(SongRow song, bool youTube)
        {
            string query = Uri.EscapeDataString(song.ToString());
            return youTube ? "https://www.youtube.com/results?search_query=" + query :
                "https://open.spotify.com/search/" + query;
        }

        private static string DirectYouTubeUrl(SongRow song)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    string html;
                    using (var client = new PlaylistClient(30000))
                    {
                        client.Headers[HttpRequestHeader.UserAgent] =
                            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                            "(KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36";
                        client.Headers[HttpRequestHeader.AcceptLanguage] =
                            "pl-PL,pl;q=0.9,en-US;q=0.8,en;q=0.7";
                        html = client.DownloadString(PlaybackSearchUrl(song, true));
                    }

                    Match video = Regex.Match(html, @"""videoId"":""(?<id>[A-Za-z0-9_-]{11})""");
                    return video.Success ? "https://www.youtube.com/watch?v=" + video.Groups["id"].Value : null;
                }
                catch (WebException)
                {
                    if (attempt == 2)
                        throw;
                    System.Threading.Thread.Sleep(1500 * (attempt + 1));
                }
            }
            return null;
        }

        private async void OpenPlayback(bool youTube)
        {
            var song = playlist.SelectedItem as SongRow;
            if (song == null || youTube && openingYouTube)
                return;

            string url = PlaybackSearchUrl(song, youTube);
            if (youTube && directYouTube.Checked)
            {
                openingYouTube = true;
                UpdatePlaybackButtons();
                try
                {
                    string directUrl = await Task.Run(() => DirectYouTubeUrl(song));
                    if (directUrl != null)
                        url = directUrl;
                }
                catch (WebException)
                {
                }
                finally
                {
                    openingYouTube = false;
                    if (!IsDisposed)
                        UpdatePlaybackButtons();
                }
            }

            if (!IsDisposed)
                OpenBrowser(url);
        }

        private string SelectedSongHistory
        {
            get
            {
                var song = playlist.SelectedItem as SongRow;
                return song == null ? null : song.HistoryUrl;
            }
        }

        private void ShowSongHistory(SongRow song)
        {
            using (var dialog = new Form())
            {
                dialog.Text = "Historia emisji — " + song;
                dialog.Font = Font;
                dialog.AutoScaleMode = AutoScaleMode.Font;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.ClientSize = new Size(660, 400);
                dialog.MinimumSize = new Size(420, 240);
                dialog.ShowInTaskbar = false;
                dialog.MinimizeBox = false;

                var content = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3 };
                content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var message = new Label { Text = "Pobieranie historii emisji…", AutoSize = true };
                var emissions = new ListBox
                {
                    Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, AccessibleName = "Historia emisji"
                };
                var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                var more = new Button { Text = "Więcej emisji", AutoSize = true, Visible = false };
                var close = new Button { Text = "Wróć do wyników", AutoSize = true, DialogResult = DialogResult.Cancel };
                actions.Controls.Add(more);
                actions.Controls.Add(close);
                content.Controls.Add(message, 0, 0);
                content.Controls.Add(emissions, 0, 1);
                content.Controls.Add(actions, 0, 2);
                dialog.Controls.Add(content);
                dialog.CancelButton = close;

                emissions.KeyDown += delegate(object sender, KeyEventArgs args)
                {
                    if (args.KeyData == Keys.Down && emissions.SelectedIndex >= 0 &&
                        emissions.SelectedIndex == emissions.Items.Count - 1)
                    {
                        args.SuppressKeyPress = true;
                        (more.Visible && more.Enabled ? more : close).Focus();
                    }
                };
                PreviewKeyDownEventHandler keepDownInPlace = delegate(object sender, PreviewKeyDownEventArgs args)
                {
                    if (args.KeyData == Keys.Down)
                        args.IsInputKey = true;
                };
                more.PreviewKeyDown += keepDownInPlace;
                close.PreviewKeyDown += keepDownInPlace;
                close.KeyDown += delegate(object sender, KeyEventArgs args)
                {
                    if (args.KeyData == Keys.Down)
                        args.SuppressKeyPress = true;
                };
                more.PreviewKeyDown += delegate(object sender, PreviewKeyDownEventArgs args)
                {
                    if (args.KeyData == Keys.Up || args.KeyData == Keys.Enter)
                        args.IsInputKey = true;
                };
                more.KeyDown += delegate(object sender, KeyEventArgs args)
                {
                    if (args.KeyData == Keys.Down)
                    {
                        args.SuppressKeyPress = true;
                        close.Focus();
                    }
                    else if (args.KeyData == Keys.Up && emissions.Items.Count > 0)
                    {
                        args.SuppressKeyPress = true;
                        emissions.SelectedIndex = emissions.Items.Count - 1;
                        emissions.Focus();
                    }
                    else if (args.KeyData == Keys.Enter)
                    {
                        args.SuppressKeyPress = true;
                        more.PerformClick();
                    }
                };

                int page = 1;
                EventHandler load = async delegate
                {
                    more.Enabled = false;
                    message.Text = "Pobieranie historii emisji…";
                    try
                    {
                        SongHistoryPage result = await Task.Run(() => LoadSongHistory(song.HistoryUrl, page));
                        if (dialog.IsDisposed)
                            return;
                        int firstNew = emissions.Items.Count;
                        emissions.Items.AddRange(result.Emissions);
                        page++;
                        more.Text = "Więcej emisji";
                        more.Visible = result.HasMore;
                        message.Text = emissions.Items.Count == 0 ? "Brak emisji w historii." :
                            "Wyświetlone emisje: " + emissions.Items.Count;
                        emissions.AccessibleDescription = result.HasMore ?
                            "Po ostatniej emisji strzałka w dół przechodzi do przycisku Więcej emisji." : null;
                        if (result.HasMore)
                            message.Text += "   •   Po ostatnim wpisie naciśnij strzałkę w dół.";
                        if (result.Emissions.Length > 0)
                        {
                            emissions.SelectedIndex = firstNew;
                            emissions.Focus();
                        }
                    }
                    catch (Exception error)
                    {
                        if (!(error is WebException || error is FormatException))
                            throw;
                        if (!dialog.IsDisposed)
                        {
                            message.Text = "Nie udało się pobrać historii emisji.";
                            more.Text = "Spróbuj ponownie";
                            more.Visible = more.Enabled = true;
                            more.Focus();
                        }
                    }
                    finally
                    {
                        if (!dialog.IsDisposed)
                            more.Enabled = true;
                    }
                };
                dialog.Shown += load;
                more.Click += load;
                dialog.ShowDialog(this);
            }
            playlist.Focus();
        }

        private void OpenBrowser(string url)
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo(url)
                {
                    UseShellExecute = true
                };
                using (System.Diagnostics.Process.Start(start))
                {
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, "Nie można otworzyć przeglądarki.", Text);
            }
        }

        private void SelectContextRow(object sender, MouseEventArgs args)
        {
            if (args.Button == MouseButtons.Right)
                playlist.SelectedIndex = playlist.IndexFromPoint(args.Location);
        }

        private void CopySong(object sender, EventArgs args)
        {
            var song = playlist.SelectedItem as SongRow;
            if (song == null)
                return;

            CopyText(song.ToString());
        }

        private async void CopyDirectYouTubeLink(object sender, EventArgs args)
        {
            var song = playlist.SelectedItem as SongRow;
            if (song == null || openingYouTube)
                return;

            openingYouTube = true;
            UpdatePlaybackButtons();
            try
            {
                string directUrl;
                try
                {
                    directUrl = await Task.Run(() => DirectYouTubeUrl(song));
                }
                catch (WebException)
                {
                    directUrl = null;
                }

                if (IsDisposed)
                    return;
                if (directUrl == null)
                {
                    MessageBox.Show(this, "Nie udało się znaleźć bezpośredniego linku YouTube.", Text);
                    return;
                }
                CopyText(directUrl);
            }
            finally
            {
                openingYouTube = false;
                if (!IsDisposed)
                    UpdatePlaybackButtons();
            }
        }

        private void CopyText(string text)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, "Schowek jest zajęty. Spróbuj ponownie.", Text);
            }
        }

        private async void RefreshBoxCalendar()
        {
            Station station = SelectedStation;
            if (!IsBox || station == null || pendingBoxCalendar == station ||
                DateTime.UtcNow - station.BoxCalendarChecked < TimeSpan.FromMinutes(5))
                return;

            pendingBoxCalendar = station;
            UpdateChoose();
            try
            {
                station.BoxLatestDate = await Task.Run(() => ReadBoxLatestDate(station));
            }
            catch (WebException)
            {
                // The playlist request can retry if the calendar is temporarily unavailable.
            }
            catch (FormatException)
            {
                // Some catalog entries do not have a public playlist.
            }
            finally
            {
                station.BoxCalendarChecked = DateTime.UtcNow;
                if (pendingBoxCalendar == station)
                    pendingBoxCalendar = null;

                if (IsBox && SelectedStation == station)
                    UpdateDateRange();

                UpdateChoose();
            }
        }

        private void UpdateDateRange()
        {
            DateTime today = Now.Date;
            if (!IsBox)
            {
                UpdateArchiveDates(today);
                UpdateHours();
                return;
            }
            Station station = SelectedStation;
            DateTime latest = station == null ? today : station.BoxLatestDate ?? today;
            DateTime earliest = latest.AddDays(-6);
            bool selectedLatest = datePicker.Value.Date == datePicker.MaxDate.Date;
            if (datePicker.MaxDate != latest || datePicker.MinDate != earliest)
            {
                datePicker.MinDate = DateTimePicker.MinimumDateTime;
                datePicker.MaxDate = latest;
                datePicker.MinDate = earliest;
                if (selectedLatest)
                    datePicker.Value = latest;
            }
            UpdateHours();
        }

        private void UpdateArchiveDates(DateTime today)
        {
            int count = (today - ArchiveStart).Days + 1;
            int previousCount = archiveDates.Items.Count;
            if (previousCount == count)
                return;

            int previousIndex = archiveDates.SelectedIndex;
            bool newestSelected = previousIndex == previousCount - 1;
            archiveDates.BeginUpdate();
            if (count < previousCount)
            {
                while (archiveDates.Items.Count > count)
                    archiveDates.Items.RemoveAt(archiveDates.Items.Count - 1);
            }
            else
            {
                archiveDates.Items.AddRange(Enumerable.Range(previousCount, count - previousCount)
                    .Select(day => (object)ArchiveStart.AddDays(day)).ToArray());
            }
            archiveDates.SelectedIndex = newestSelected ? count - 1 : Math.Min(previousIndex, count - 1);
            archiveDates.EndUpdate();
        }

        private void NavigateArchiveDate(object sender, KeyEventArgs args)
        {
            if (archiveDates.SelectedIndex < 0)
                return;

            DateTime selected = (DateTime)archiveDates.SelectedItem;
            DateTime target;
            switch (args.KeyData)
            {
                case Keys.Left:
                    target = selected.AddMonths(-1);
                    break;
                case Keys.Right:
                    target = selected.AddMonths(1);
                    break;
                case Keys.Alt | Keys.Left:
                    target = selected.AddYears(-1);
                    break;
                case Keys.Alt | Keys.Right:
                    target = selected.AddYears(1);
                    break;
                case Keys.PageUp:
                    target = selected.AddDays(-14);
                    break;
                case Keys.PageDown:
                    target = selected.AddDays(14);
                    break;
                default:
                    return;
            }

            DateTime last = (DateTime)archiveDates.Items[archiveDates.Items.Count - 1];
            if (target < ArchiveStart)
                target = ArchiveStart;
            else if (target > last)
                target = last;
            archiveDates.SelectedIndex = (target - ArchiveStart).Days;
            ((Control.ControlAccessibleObject)archiveDates.AccessibilityObject)
                .NotifyClients(AccessibleEvents.ValueChange);
            args.SuppressKeyPress = true;
        }

        private void UpdateHours()
        {
            if (!IsBox && archiveDates.SelectedIndex < 0)
                return;

            DateTime now = Now;
            int lastHour = !IsBox && SelectedDate == now.Date ? now.Hour : 23;
            if (hours.Items.Count == lastHour + 2)
                return;

            int selected = hours.SelectedIndex;
            hours.BeginUpdate();
            hours.Items.Clear();
            hours.Items.Add("Cały dzień");
            for (int hour = 0; hour <= lastHour; hour++)
                hours.Items.Add(string.Format("{0:00}:00 – {1:00}:00", hour, (hour + 1) % 24));
            hours.SelectedIndex = selected < 0 ? lastHour + 1 : Math.Min(selected, lastHour + 1);
            hours.EndUpdate();
        }

        private async void LoadSelected(object sender, EventArgs args)
        {
            if (!sources.Enabled)
                return;

            UpdateHours();
            DateTime date = SelectedDate;
            int? hour = hours.SelectedIndex == 0 ? (int?)null : hours.SelectedIndex - 1;
            Station station = SelectedStation;
            if (station == null)
                return;

            string range = (string)hours.SelectedItem;
            if (IsBox)
                range += " (czas stacji)";
            string period = date.ToString("d MMMM yyyy", Polish) + ", " + range;
            sources.Enabled = archiveDates.Enabled = datePicker.Enabled = hours.Enabled = false;
            ClearDisplayedPlaylist();
            songMore.Hide();
            bool focusPlaylist = false;
            bool emptyPlaylist = false;
            var log = new PlaylistLog(station, date, hour);
            int attempt = 0;
            try
            {
                while (true)
                {
                    status.Text = "Pobieranie playlisty…";
                    log.Add("");
                    log.Add("Attempt " + ++attempt + " at " + DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    SongRow[] tracks;
                    try
                    {
                        tracks = await Task.Run(() => LoadStation(station, date, hour, log));
                    }
                    catch (Exception error)
                    {
                        if (!(error is WebException || error is FormatException))
                            throw;
                        log.RecordFailure(error);
                        if (RetryPlaylist(log))
                            continue;
                        break;
                    }

                    foreach (SongRow track in tracks)
                    {
                        playlist.Items.Add(track.Time);
                        playlist.Items.Add(track);
                    }
                    displayedPlaylist = new PlaylistExport(station, date, range, hour, tracks);
                    savePlaylist.Enabled = true;
                    status.Text = period + (tracks.Length == 0 ? "   •   Brak utworów" :
                        "   •   Liczba utworów: " + tracks.Length);
                    focusPlaylist = tracks.Length > 0;
                    emptyPlaylist = tracks.Length == 0;
                    break;
                }
            }
            finally
            {
                sources.Enabled = archiveDates.Enabled = datePicker.Enabled = hours.Enabled = true;
                UpdateChoose();
            }

            if (focusPlaylist)
                playlist.Focus();
            else
            {
                if (emptyPlaylist)
                    MessageBox.Show(this, "Serwis nie zawiera playlisty w wybranym zakresie czasu",
                        "Brak utworów", MessageBoxButtons.OK, MessageBoxIcon.Information);
                choose.Focus();
            }
        }

        private void ClearDisplayedPlaylist()
        {
            displayedPlaylist = null;
            savePlaylist.Enabled = false;
            playlist.Items.Clear();
            UpdatePlaybackButtons();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == (Keys.Alt | Keys.F) && !IsSettings)
            {
                (IsSongSearch ? songQuery : (IsBox ? boxQuery : stationQuery)).Focus();
                return true;
            }
            if (keyData == (Keys.Alt | Keys.W) && !IsSettings)
            {
                (IsSongSearch ? songFind : choose).PerformClick();
                return true;
            }
            if (keyData == (Keys.Control | Keys.S) && !IsSettings && savePlaylist.Enabled)
            {
                savePlaylist.PerformClick();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        private void SaveDisplayedPlaylist(object sender, EventArgs args)
        {
            PlaylistExport export = displayedPlaylist;
            if (export == null)
                return;

            using (var picker = new SaveFileDialog())
            {
                picker.Title = "Zapisz playlistę do pliku";
                picker.Filter = "Plik tekstowy (*.txt)|*.txt|Plik CSV (*.csv)|*.csv|Plik JSON (*.json)|*.json";
                picker.FileName = export.FileName;
                picker.AddExtension = true;
                picker.RestoreDirectory = true;
                if (picker.ShowDialog(this) != DialogResult.OK)
                    return;

                try
                {
                    export.Save(picker.FileName, picker.FilterIndex);
                    MessageBox.Show(this, "Playlista została zapisana.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception error)
                {
                    if (!(error is IOException || error is UnauthorizedAccessException))
                        throw;
                    MessageBox.Show(this, "Nie można zapisać playlisty w tym miejscu. Wybierz inny folder.",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private bool RetryPlaylist(PlaylistLog log)
        {
            status.Text = "Nie można pobrać playlisty.";
            using (var dialog = new Form())
            {
                dialog.Text = Text;
                dialog.Font = Font;
                dialog.AutoScaleMode = AutoScaleMode.Font;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MinimizeBox = dialog.MaximizeBox = dialog.ShowInTaskbar = false;
                dialog.AutoSize = true;
                dialog.AutoSizeMode = AutoSizeMode.GrowAndShrink;

                var content = new FlowLayoutPanel
                {
                    AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16)
                };
                content.Controls.Add(new Label { Text = status.Text, AutoSize = true });
                content.Controls.Add(new Label
                {
                    Text = "Zapisz log, aby można było sprawdzić przyczynę błędu.",
                    AutoSize = true
                });
                var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 10, 0, 0) };
                var retry = new Button { Text = "Spróbuj ponownie", AutoSize = true, DialogResult = DialogResult.Retry };
                var cancel = new Button { Text = "Anuluj", AutoSize = true, DialogResult = DialogResult.Cancel };
                var save = new Button { Text = "Zapisz log", AutoSize = true };
                save.Click += delegate { SavePlaylistLog(dialog, log); };
                buttons.Controls.Add(save);
                buttons.Controls.Add(retry);
                buttons.Controls.Add(cancel);
                content.Controls.Add(buttons);
                dialog.Controls.Add(content);
                dialog.AcceptButton = retry;
                dialog.CancelButton = cancel;
                dialog.ActiveControl = save;
                return dialog.ShowDialog(this) == DialogResult.Retry;
            }
        }

        private static void SavePlaylistLog(Form owner, PlaylistLog log)
        {
            using (var picker = new SaveFileDialog())
            {
                picker.Title = "Zapisz log błędu pobierania playlisty";
                picker.Filter = "Plik logu (*.log)|*.log";
                picker.DefaultExt = "log";
                picker.AddExtension = true;
                picker.RestoreDirectory = true;
                picker.FileName = "RadioPlaylistChecker-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log";
                if (picker.ShowDialog(owner) != DialogResult.OK)
                    return;

                try
                {
                    log.Save(picker.FileName);
                    MessageBox.Show(owner, "Log został zapisany.", owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception error)
                {
                    if (!(error is IOException || error is UnauthorizedAccessException))
                        throw;
                    MessageBox.Show(owner, "Nie można zapisać logu w tym miejscu. Wybierz inny folder.",
                        owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }
}
