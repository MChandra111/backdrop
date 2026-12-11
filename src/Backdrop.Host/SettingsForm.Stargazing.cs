using System.Diagnostics;

namespace Backdrop.Host;

/// <summary>Settings section "Sky": home, drive limits, own spots and previews for the Sky widget.</summary>
internal sealed partial class SettingsForm
{
    private TextBox _skyHome = null!;
    private NumericUpDown _skyWeeknight = null!;
    private NumericUpDown _skyWeekend = null!;
    private readonly List<(TextBox Name, TextBox Point, NumericUpDown Darkness)> _skySpots = [];

    /// <summary>A preview button was clicked (null = stop). Uses the saved settings, not unsaved edits.</summary>
    public event EventHandler<SkyPreview?>? SkyPreviewRequested;

    private Control BuildStargazingPanel(StargazingSettings sky)
    {
        _skyHome = new TextBox
        {
            Text = sky is { HomeLat: { } lat, HomeLon: { } lon } ? StargazingSettings.FormatPoint(lat, lon, 2) : "",
            PlaceholderText = "latitude, longitude",
            Width = 200,
        };
        _skyWeeknight = Minutes(sky.WeeknightMaxMinutes);
        _skyWeekend = Minutes(sky.WeekendMaxMinutes);

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true };
        AddRow(grid, "Home", _skyHome);
        AddRow(grid, "Longest drive, one way (minutes)", _skyWeeknight);
        AddRow(grid, "Same on Friday and Saturday", _skyWeekend);

        var spots = new TableLayoutPanel { ColumnCount = 3, AutoSize = true };
        foreach (string header in new[] { "Name", "Latitude, longitude", "Darkness" })
        {
            spots.Controls.Add(new Label { Text = header, AutoSize = true, ForeColor = SystemColors.GrayText });
        }

        for (int i = 0; i < StargazingSettings.MaxOwnSpots; i++)
        {
            var own = i < sky.OwnSpots.Count ? sky.OwnSpots[i] : null;
            var name = new TextBox { Text = own?.Name ?? "", Width = 190, MaxLength = OwnSpot.MaxNameLength };
            var point = new TextBox { Text = own is null ? "" : StargazingSettings.FormatPoint(own.Lat, own.Lon, 4), Width = 190 };
            var darkness = new NumericUpDown
            {
                Minimum = 17, Maximum = 22, DecimalPlaces = 1, Increment = 0.1m, Width = 80,
                Value = (decimal)Math.Clamp(own?.Darkness ?? 21, 17, 22),
            };
            _tips.SetToolTip(darkness, "Night sky brightness (mag/arcsec²): city 18, countryside 21, desert 22. " +
                $"Spots below {Stargazing.MinDarkness} are never suggested. Light pollution maps show it.");
            _skySpots.Add((name, point, darkness));
            spots.Controls.AddRange([name, point, darkness]);
        }

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        layout.Controls.Add(grid);
        layout.Controls.Add(Hint("In Google Maps, right-click a place and click the numbers to copy them. Home is rounded to " +
            "about 1 km and saved only on this PC. While the Sky widget is on, that rounded point goes to Open-Meteo once an " +
            "hour for the weather (not from 6 to 10 PM), which keeps its request logs, with your IP address, for 90 days. It also " +
            "goes once to OpenStreetMap's routing server for the drive times, and again only if home or a spot changes."));
        layout.Controls.Add(Heading("My spots"));
        layout.Controls.Add(spots);
        layout.Controls.Add(Heading("Drive from home"));
        layout.Controls.Add(new Label { Text = DriveList(sky), AutoSize = true, MaximumSize = new Size(540, 0) });

        layout.Controls.Add(Heading("Preview the weather"));
        layout.Controls.Add(Previews(
            ("Rain later", SkyPreview.WeatherRainLater), ("Clear day", SkyPreview.WeatherClear), ("Rain", SkyPreview.WeatherRain),
            ("Storm", SkyPreview.WeatherStorm), ("Snow", SkyPreview.WeatherSnow), ("Fog", SkyPreview.WeatherFog),
            ("Wind", SkyPreview.WeatherWind), ("Clear night", SkyPreview.WeatherNight), ("Offline", SkyPreview.WeatherOffline), ("Stop", null)));
        layout.Controls.Add(Heading("Preview the evening view"));
        layout.Controls.Add(Previews(
            ("Tonight at 7 PM", SkyPreview.Tonight), ("Sample: good", SkyPreview.SampleGood), ("Sample: bad", SkyPreview.SampleBad),
            ("Sample: offline", SkyPreview.SampleOffline), ("Stop", null)));
        layout.Controls.Add(Hint("Shows on the wallpaper for 5 minutes, with the saved settings. The Sky widget must be ticked " +
            "under Wallpaper. It normally shows the stargazing answer from 6 to 10 PM and the weather the rest of the day."));
        layout.Controls.Add(Link("Weather data by Open-Meteo.com (CC BY 4.0)", "https://open-meteo.com/"));
        layout.Controls.Add(Link("Drive times: OSRM / FOSSGIS, © OpenStreetMap contributors", "https://www.openstreetmap.org/copyright"));
        layout.Controls.Add(Link("Wrong road? Fix the map", "https://www.openstreetmap.org/fixthemap"));
        return layout;

        FlowLayoutPanel Previews(params (string Text, SkyPreview? Preview)[] items)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(560, 0) };
            foreach (var (text, preview) in items)
            {
                var button = new Button { Text = text, AutoSize = true };
                button.Click += (_, _) => SkyPreviewRequested?.Invoke(this, preview);
                panel.Controls.Add(button);
            }

            return panel;
        }

        static NumericUpDown Minutes(int value) => new() { Minimum = 10, Maximum = 300, Increment = 5, Value = Math.Clamp(value, 10, 300), Width = 90 };

        static Label Heading(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 14, 3, 4) };

        static Label Hint(string text) =>
            new() { Text = text, AutoSize = true, MaximumSize = new Size(540, 0), Margin = new Padding(3, 6, 3, 3), ForeColor = SystemColors.GrayText };

        static void AddRow(TableLayoutPanel grid, string label, Control input)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) });
            grid.Controls.Add(input);
        }

        static LinkLabel Link(string text, string url)
        {
            var link = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(3, 6, 3, 0), LinkColor = Theme.Accent };
            link.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); // default browser
            return link;
        }
    }

    /// <summary>The looked-up times, so they can be compared with a map app.</summary>
    private static string DriveList(StargazingSettings sky)
    {
        if (!sky.HasHome)
        {
            return "Set your home first.";
        }

        var known = sky.AllSpots()
            .Select(s => (s.Name, Minutes: sky.DriveMinutes.GetValueOrDefault(StargazingSettings.DriveKey(s))))
            .Where(s => s.Minutes is > 0 and < StargazingSettings.Unreachable).OrderBy(s => s.Minutes).ToList();
        return known.Count == 0
            ? "Looked up at the next evening update or preview; reopen Settings to see them."
            : string.Join("\n", known.Select(s => $"{s.Minutes / 60} h {s.Minutes % 60:00}   {s.Name}"));
    }

    private bool TryCollectStargazing(out StargazingSettings result)
    {
        result = new StargazingSettings
        {
            WeeknightMaxMinutes = (int)_skyWeeknight.Value,
            WeekendMaxMinutes = (int)_skyWeekend.Value,
        };
        if (_skyHome.Text.Trim().Length > 0)
        {
            if (!StargazingSettings.TryParsePoint(_skyHome.Text, out double lat, out double lon))
            {
                return Invalid("Home");
            }

            (result.HomeLat, result.HomeLon) = (lat, lon);
        }

        foreach (var (name, point, darkness) in _skySpots)
        {
            if (point.Text.Trim().Length == 0 && name.Text.Trim().Length == 0)
            {
                continue; // unused row
            }

            if (!StargazingSettings.TryParsePoint(point.Text, out double lat, out double lon))
            {
                return Invalid(name.Text.Trim().Length > 0 ? $"\"{name.Text.Trim()}\"" : "My spot");
            }

            result.OwnSpots.Add(new OwnSpot { Name = name.Text, Lat = lat, Lon = lon, Darkness = (double)darkness.Value });
        }

        return true;

        bool Invalid(string what)
        {
            MessageBox.Show(this, $"{what} in Sky needs a position like \"31.5, -97.1\" (latitude, longitude).",
                "Backdrop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }
}
