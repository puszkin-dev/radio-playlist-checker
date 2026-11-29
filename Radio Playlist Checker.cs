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
[assembly: System.Reflection.AssemblyVersion("0.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.1.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.1")]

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
        private readonly string text;

        internal SongRow(string time, string text)
        {
            Time = time;
            this.text = text;
        }

        public override string ToString()
        {
            return text;
        }
    }

    private static SongRow[] LoadStation(Station station, DateTime date, int hour, PlaylistLog log)
    {
        if (station.BoxPath != null)
            return LoadBoxPlaylist(station, date, hour, log);

        string url = string.Format(CultureInfo.InvariantCulture,
            "https://www.odsluchane.eu/szukaj.php?r={0}&date={1:dd-MM-yyyy}&time_from={2}&time_to={3}",
            station.id, date, hour, (hour + 1) % 24);
        using (var client = new PlaylistClient())
        {
            string page = log.Download(client, url, "odSluchane.eu playlist");
            if (!page.Contains("<selektor") || !page.Contains("date-default="))
                throw new FormatException("Unexpected playlist page.");

            const string pattern = @"<tr\b[^>]*>\s*<td\b[^>]*>\s*(?<time>\d{1,2}:\d{2}(?::\d{2})?)\s*</td>\s*<td\b[^>]*>\s*<a\b[^>]*class=""title-link""[^>]*>(?<title>.*?)</a>";
            SongRow[] rows = ParseRows(page, pattern, hour, newestFirst: false);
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

    private static SongRow[] LoadBoxPlaylist(Station station, DateTime date, int hour, PlaylistLog log)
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
            return ParseRows(page, pattern, hour, newestFirst: true);
        }
    }

    private static SongRow[] ParseRows(string page, string pattern, int hour, bool newestFirst)
    {
        var matches = Regex.Matches(page, pattern, RegexOptions.Singleline | RegexOptions.IgnoreCase).Cast<Match>();
        var rows = new List<SongRow>();
        foreach (Match match in newestFirst ? matches.Reverse() : matches)
        {
            string time = match.Groups["time"].Value;
            if (int.Parse(time.Substring(0, time.IndexOf(':')), CultureInfo.InvariantCulture) != hour)
                continue;

            string title = PlainText(match.Groups["title"].Value);
            if (title.Length > 0)
                rows.Add(new SongRow(time.StartsWith("0", StringComparison.Ordinal) ? time.Substring(1) : time, title));
        }
        return rows.OrderBy(row => row.Time, StringComparer.Ordinal).ToArray();
    }

    private sealed class PlaylistLog
    {
        private readonly StringBuilder lines = new StringBuilder();

        internal PlaylistLog(Station station, DateTime date, int hour)
        {
            Add("Radio Playlist Checker " + typeof(RadioPlaylistChecker).Assembly.GetName().Version);
            Add("UTC: " + DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            Add("OS: " + Environment.OSVersion.VersionString + "; CLR: " + Environment.Version);
            Add("TLS settings: " + ServicePointManager.SecurityProtocol);
            Add("Source: " + (station.BoxPath == null ? "odSluchane.eu" : "Online Radio Box"));
            Add("Station: " + station.ToString().Replace("\r", " ").Replace("\n", " "));
            Add(string.Format(CultureInfo.InvariantCulture, "Requested date and hour: {0:yyyy-MM-dd} {1:00}:00", date, hour));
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
        internal PlaylistClient()
        {
            Encoding = Encoding.UTF8;
            Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
        }

        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest request = base.GetWebRequest(address);
            request.Timeout = 12000;
            ((HttpWebRequest)request).ReadWriteTimeout = 12000;
            return request;
        }
    }

    private sealed class PlaylistWindow : Form
    {
        private readonly TabControl sources = new TabControl();
        private readonly ComboBox stations = new ComboBox();
        private readonly TextBox stationQuery = new TextBox();
        private readonly Station[] odsluchaneCatalog = LoadStations();
        private readonly ComboBox boxStations = new ComboBox();
        private readonly TextBox boxQuery = new TextBox();
        private readonly Button boxFind = new Button();
        private bool searchingBox;
        private Station pendingBoxCalendar;

        private bool IsBox { get { return sources.SelectedIndex == 1; } }
        private Station SelectedStation
        {
            get { return (Station)(IsBox ? boxStations.SelectedItem : stations.SelectedItem); }
        }
        private readonly DateTimePicker datePicker = new DateTimePicker();
        private readonly ComboBox hours = new ComboBox();
        private readonly Button choose = new Button();
        private readonly Label status = new Label();
        private readonly ListBox playlist = new ListBox();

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
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 165));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            sources.Dock = DockStyle.Fill;
            var odsluchane = AddSource("odSluchane.eu");
            var box = AddSource("Online Radio Box");

            AddFilter(odsluchane, "Szukaj stacji po nazwie", stationQuery, 410);
            AddFilter(odsluchane, "Wybierz stację", stations, 410);
            stations.MaxDropDownItems = 16;
            stations.AutoCompleteSource = AutoCompleteSource.ListItems;
            stations.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            stations.Items.AddRange(odsluchaneCatalog);
            stations.SelectedItem = odsluchaneCatalog.First(station => station.id == 3);

            var boxSelection = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            box.Controls.Add(boxSelection);
            AddFilter(boxSelection, "Wybierz stację", boxStations, 410);
            var browse = new Button { Text = "Katalog krajów", AutoSize = true, Margin = new Padding(0, 24, 0, 0) };
            browse.Click += delegate
            {
                Station station = BrowseBoxCatalog();
                if (station != null)
                {
                    SelectBoxStation(station);
                    boxStations.Focus();
                }
            };
            boxSelection.Controls.Add(browse);
            boxStations.MaxDropDownItems = 16;
            boxStations.AutoCompleteSource = AutoCompleteSource.ListItems;
            boxStations.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            boxStations.Sorted = true;
            Station[] boxCatalog = LoadBoxCatalog();
            boxStations.Items.AddRange(boxCatalog);
            boxStations.SelectedItem = boxCatalog.FirstOrDefault(station => station.BoxPath == "/pl/radioeska/");

            var search = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            box.Controls.Add(search);
            AddFilter(search, "Nazwa lub adres stacji Online Radio Box", boxQuery, 400);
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
            layout.Controls.Add(sources, 0, 0);

            var filters = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 0, 0, 10) };
            datePicker.Format = DateTimePickerFormat.Custom;
            datePicker.CustomFormat = "dd.MM.yyyy";
            AddFilter(filters, "Wybierz datę", datePicker, 145);
            AddFilter(filters, "Wybierz godzinę", hours, 135);
            choose.Text = "Wybierz";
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
            };
            playlist.KeyDown += NavigatePlaylist;
            playlist.MouseDown += SelectContextRow;

            var menu = new ContextMenuStrip();
            var copy = new ToolStripMenuItem("Kopiuj", null, CopySong);
            menu.Items.Add(copy);
            menu.Opening += delegate { copy.Enabled = playlist.SelectedItem is SongRow; };
            playlist.ContextMenuStrip = menu;
            Disposed += delegate { menu.Dispose(); };

            layout.Controls.Add(playlist, 0, 2);

            status.AutoSize = true;
            status.Padding = new Padding(0, 8, 0, 0);
            status.Text = "Wybierz stację, datę i godzinę.";
            layout.Controls.Add(status, 0, 3);

            datePicker.ValueChanged += delegate { UpdateHours(); };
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
                playlist.Items.Clear();
                UpdateDateRange();
                UpdateChoose();
                status.Text = IsBox ? "Wybierz lub wyszukaj stację. Archiwum z ostatnich 7 dni, czas stacji." :
                    "Wybierz stację, datę i godzinę.";
                RefreshBoxCalendar();
            };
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
            choose.Enabled = sources.Enabled && SelectedStation != null && (!IsBox || (!searchingBox && pendingBoxCalendar != SelectedStation));
            AcceptButton = choose;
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

            playlist.Items.Clear();
            UpdateChoose();
            status.Text = "Szukanie stacji…";
            try
            {
                Station[] results = await Task.Run(() => SearchBox(query));
                foreach (Station station in results)
                    RememberBoxStation(station);
                if (results.Length > 0)
                    SelectBoxStation(results[0]);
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

        private Station RememberBoxStation(Station station)
        {
            Station previous = boxStations.Items.Cast<Station>().FirstOrDefault(item => item.BoxPath == station.BoxPath);
            if (previous != null)
                return previous;

            boxStations.Items.Add(station);
            return station;
        }

        private void SelectBoxStation(Station station)
        {
            boxStations.SelectedItem = RememberBoxStation(station);
        }

        private Station BrowseBoxCatalog()
        {
            using (var dialog = new Form())
            {
                dialog.Text = "Katalog stacji Online Radio Box";
                dialog.Font = Font;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MinimizeBox = dialog.MaximizeBox = dialog.ShowInTaskbar = false;
                dialog.AutoSize = true;
                dialog.AutoSizeMode = AutoSizeMode.GrowAndShrink;

                var panel = new FlowLayoutPanel
                {
                    AutoSize = true, Padding = new Padding(12), FlowDirection = FlowDirection.TopDown, WrapContents = false
                };
                var filters = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                var countries = new ComboBox { DisplayMember = "Value" };
                var pages = new ComboBox();
                var results = new ComboBox { MaxDropDownItems = 16 };
                AddFilter(filters, "Wybierz kraj", countries, 260);
                AddFilter(filters, "Wybierz stronę", pages, 108);
                panel.Controls.Add(filters);
                AddFilter(panel, "Wybierz stację", results, 400);
                var message = new Label { AutoSize = true };
                panel.Controls.Add(message);

                var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                var use = new Button { Text = "Wybierz stację", AutoSize = true, DialogResult = DialogResult.OK, Enabled = false };
                var retry = new Button { Text = "Ponów pobieranie", AutoSize = true, Enabled = false };
                var cancel = new Button { Text = "Anuluj", AutoSize = true, DialogResult = DialogResult.Cancel };
                buttons.Controls.Add(use);
                buttons.Controls.Add(retry);
                buttons.Controls.Add(cancel);
                panel.Controls.Add(buttons);
                dialog.Controls.Add(panel);
                dialog.AcceptButton = use;
                dialog.CancelButton = cancel;

                Dictionary<string, string> catalog;
                using (var stream = typeof(RadioPlaylistChecker).Assembly.GetManifestResourceStream("BoxCountries.json"))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    catalog = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(reader.ReadToEnd());

                countries.Items.AddRange(catalog.OrderBy(item => item.Value, StringComparer.Create(Polish, true))
                    .Cast<object>().ToArray());
                countries.SelectedItem = new KeyValuePair<string, string>("pl", catalog["pl"]);
                countries.AutoCompleteSource = AutoCompleteSource.ListItems;
                countries.AutoCompleteMode = AutoCompleteMode.SuggestAppend;

                bool loading = false;
                EventHandler loadPage = async delegate
                {
                    if (loading || countries.SelectedItem == null)
                        return;
                    loading = true;
                    int page = Math.Max(0, pages.SelectedIndex);
                    var country = (KeyValuePair<string, string>)countries.SelectedItem;
                    countries.Enabled = pages.Enabled = results.Enabled = use.Enabled = retry.Enabled = false;
                    results.Items.Clear();
                    message.Text = "Pobieranie listy stacji…";
                    try
                    {
                        BoxCatalogPage loaded = await Task.Run(() => LoadBoxCountryPage(country.Key, page));
                        if (dialog.IsDisposed)
                            return;
                        pages.Items.Clear();
                        pages.Items.AddRange(Enumerable.Range(1, loaded.PageCount).Cast<object>().ToArray());
                        pages.SelectedIndex = page;
                        results.Items.AddRange(loaded.Stations);
                        results.SelectedIndex = 0;
                        use.Enabled = results.Enabled = true;
                        message.Text = "Strona " + (page + 1) + " z " + loaded.PageCount +
                            "   •   Stacje na stronie: " + loaded.Stations.Length;
                    }
                    catch (Exception error)
                    {
                        if (!(error is WebException || error is FormatException))
                            throw;
                        if (!dialog.IsDisposed)
                        {
                            message.Text = "Nie można pobrać listy stacji.";
                            retry.Enabled = true;
                        }
                    }
                    finally
                    {
                        loading = false;
                        if (!dialog.IsDisposed)
                        {
                            countries.Enabled = true;
                            pages.Enabled = pages.Items.Count > 0;
                        }
                    }
                };
                dialog.Shown += loadPage;
                retry.Click += loadPage;
                pages.SelectionChangeCommitted += loadPage;
                countries.SelectionChangeCommitted += delegate(object sender, EventArgs args)
                {
                    pages.Items.Clear();
                    loadPage(sender, args);
                };
                return dialog.ShowDialog(this) == DialogResult.OK ? (Station)results.SelectedItem : null;
            }
        }

        private static void AddFilter(FlowLayoutPanel filters, string caption, Control input, int width)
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
        }

        private void NavigatePlaylist(object sender, KeyEventArgs args)
        {
            if (args.KeyCode == Keys.Left || args.KeyCode == Keys.Right)
            {
                args.SuppressKeyPress = true;
                return;
            }

            if (args.KeyData != Keys.Down || playlist.SelectedIndex >= 0 || playlist.Items.Count == 0)
                return;

            playlist.SelectedIndex = 0;
            args.SuppressKeyPress = true;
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

            try
            {
                Clipboard.SetText(song.ToString());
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
            Station station = SelectedStation;
            DateTime latest = IsBox && station != null ? station.BoxLatestDate ?? today : today;
            DateTime earliest = IsBox ? latest.AddDays(-6) : DateTimePicker.MinimumDateTime;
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

        private void UpdateHours()
        {
            DateTime now = Now;
            int lastHour = datePicker.Value.Date == now.Date && !IsBox ? now.Hour : 23;
            if (hours.Items.Count == lastHour + 1)
                return;

            int selected = hours.SelectedIndex;
            hours.BeginUpdate();
            hours.Items.Clear();
            for (int hour = 0; hour <= lastHour; hour++)
                hours.Items.Add(string.Format("{0:00}:00 – {1:00}:00", hour, (hour + 1) % 24));
            hours.SelectedIndex = selected < 0 ? lastHour : Math.Min(selected, lastHour);
            hours.EndUpdate();
        }

        private async void LoadSelected(object sender, EventArgs args)
        {
            UpdateHours();
            DateTime date = datePicker.Value.Date;
            int hour = hours.SelectedIndex;
            Station station = SelectedStation;
            if (station == null)
                return;

            string period = date.ToString("d MMMM yyyy", Polish) + ", " + hours.SelectedItem;
            if (IsBox)
                period += " (czas stacji)";
            sources.Enabled = datePicker.Enabled = hours.Enabled = choose.Enabled = false;
            playlist.Items.Clear();
            bool focusPlaylist = false;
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
                    status.Text = period + (tracks.Length == 0 ? "   •   Brak utworów" :
                        "   •   Liczba utworów: " + tracks.Length);
                    focusPlaylist = tracks.Length > 0;
                    break;
                }
            }
            finally
            {
                sources.Enabled = datePicker.Enabled = hours.Enabled = true;
                UpdateChoose();
            }

            if (focusPlaylist)
                playlist.Focus();
            else
                choose.Focus();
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
