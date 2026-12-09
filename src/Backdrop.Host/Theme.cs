using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace Backdrop.Host;

/// <summary>One mood's colours for the WinForms windows (opaque: controls can't blend).</summary>
internal sealed record Palette(
    Color Bg, Color Surface, Color Hover, Color Edge, Color EdgeStrong,
    Color Ink, Color Ink2, Color Ink3,
    Color Accent, Color AccentInk, Color AccentHover, Color AccentDown, Color AccentDim, Color AccentSoft,
    Color Page, bool Dark);

/// <summary>
/// The Phase 7c cozy look for the WinForms windows (Settings, pause dialog, prompt, block overlay).
/// Colours mirror the CSS tokens in wwwroot/dashboard.css for each mood — keep the two in step.
/// WinForms has no CSS, so <see cref="Apply"/> walks a control tree once and colours each control
/// by type; containers keep theming controls added later (Settings builds editors on the fly).
/// A window takes the mood in effect when it is created; <see cref="Retheme"/> recolours one that
/// stays open across a mood change.
/// </summary>
internal static class Theme
{
    public static readonly Palette Sunroom = new(
        Bg: Color.FromArgb(251, 245, 230),          // warm paper (--card-solid)
        Surface: Color.FromArgb(255, 252, 244),     // inputs, lists
        Hover: Color.FromArgb(241, 232, 210),
        Edge: Color.FromArgb(230, 218, 192),        // --card-edge over paper
        EdgeStrong: Color.FromArgb(205, 191, 159),
        Ink: Color.FromArgb(45, 58, 56),            // --ink-1
        Ink2: Color.FromArgb(93, 107, 103),         // --ink-2
        Ink3: Color.FromArgb(132, 142, 137),        // --ink-3 (a touch darker: small text on cream)
        Accent: Color.FromArgb(47, 143, 134),       // teal --accent
        AccentInk: Color.FromArgb(255, 250, 240),
        AccentHover: Color.FromArgb(58, 160, 149),
        AccentDown: Color.FromArgb(38, 118, 111),
        AccentDim: Color.FromArgb(169, 207, 202),
        AccentSoft: Color.FromArgb(220, 237, 233),  // --accent-soft over paper
        Page: Color.FromArgb(248, 237, 210),        // sky behind the page before it paints
        Dark: false);

    public static readonly Palette Dusk = new(
        Bg: Color.FromArgb(23, 58, 59),             // deep teal
        Surface: Color.FromArgb(31, 70, 69),
        Hover: Color.FromArgb(40, 81, 80),
        Edge: Color.FromArgb(47, 88, 86),
        EdgeStrong: Color.FromArgb(75, 112, 108),
        Ink: Color.FromArgb(248, 238, 214),         // cream
        Ink2: Color.FromArgb(207, 216, 201),
        Ink3: Color.FromArgb(143, 165, 156),
        Accent: Color.FromArgb(243, 210, 122),      // lamp yellow
        AccentInk: Color.FromArgb(31, 59, 56),
        AccentHover: Color.FromArgb(247, 221, 152),
        AccentDown: Color.FromArgb(221, 187, 98),
        AccentDim: Color.FromArgb(92, 100, 80),
        AccentSoft: Color.FromArgb(58, 79, 68),
        Page: Color.FromArgb(29, 85, 81),
        Dark: true);

    public static Palette Current { get; private set; } = Sunroom;

    /// <summary>Switch palettes (Look.cs resolved a new mood). Open windows: see <see cref="Retheme"/>.</summary>
    public static void SetMood(Mood mood)
    {
        Current = mood == Mood.Dusk ? Dusk : Sunroom;
    }

    // The names the windows already use; they read the current palette.
    public static Color Bg => Current.Bg;
    public static Color Surface => Current.Surface;
    public static Color Hover => Current.Hover;
    public static Color Edge => Current.Edge;
    public static Color EdgeStrong => Current.EdgeStrong;
    public static Color Ink => Current.Ink;
    public static Color Ink2 => Current.Ink2;
    public static Color Ink3 => Current.Ink3;
    public static Color Accent => Current.Accent;
    public static Color AccentInk => Current.AccentInk;
    public static Color AccentDim => Current.AccentDim;
    public static Color PageBackground => Current.Page;

    /// <summary>Text font. Segoe UI: GDI can't use the dashboard's bundled woff2 Nunito.</summary>
    public static Font Ui(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style);

    /// <summary>Numbers / small labels. Segoe UI Semibold: closer to rounded Nunito than a mono face.</summary>
    public static Font Num(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI Semibold", size, style);

    /// <summary>Title bar (dark only at Dusk) + mood colours for a whole window.</summary>
    public static void ApplyWindow(Form form)
    {
        form.BackColor = Bg;
        form.ForeColor = Ink;
        if (form.IsHandleCreated)
        {
            ApplyTitleBar(form);
        }

        form.HandleCreated += (_, _) => ApplyTitleBar(form);
        Apply(form);
    }

    /// <summary>Colour a control and everything under it, now and when children are added later.</summary>
    public static void Apply(Control control)
    {
        Style(control);
        if (control is ContainerControl or Panel or TableLayoutPanel or FlowLayoutPanel or GroupBox or Form)
        {
            control.ControlAdded += (_, e) => { if (e.Control is { } c) Apply(c); };
        }

        foreach (Control child in control.Controls)
        {
            Apply(child);
        }
    }

    /// <summary>
    /// Recolour an open window after a mood change: every colour that was a slot of the previous
    /// palette becomes the same slot of the current one (custom colours are left alone). There are
    /// only two moods, so "previous" is always the other one; a window already in the current
    /// mood is left as it is.
    /// </summary>
    public static void Retheme(Control form)
    {
        var map = new Dictionary<int, Color>();
        var previous = Current == Dusk ? Sunroom : Dusk;
        foreach (var (from, to) in Slots(previous).Zip(Slots(Current)))
        {
            map.TryAdd(from.ToArgb(), to);
        }

        Recolour(form, map);
        if (form is Form { FormBorderStyle: not FormBorderStyle.None } && form.IsHandleCreated)
        {
            ApplyTitleBar((Form)form);
        }

        form.Invalidate(invalidateChildren: true);

        static IEnumerable<Color> Slots(Palette p) =>
            [p.Bg, p.Surface, p.Hover, p.Edge, p.EdgeStrong, p.Ink, p.Ink2, p.Ink3,
             p.Accent, p.AccentInk, p.AccentHover, p.AccentDown, p.AccentDim, p.AccentSoft];

        static void Recolour(Control c, Dictionary<int, Color> map)
        {
            if (map.TryGetValue(c.BackColor.ToArgb(), out var back)) c.BackColor = back;
            if (map.TryGetValue(c.ForeColor.ToArgb(), out var fore)) c.ForeColor = fore;
            if (c is Button b) StyleButton(b);
            if (c is ListView lv)
            {
                foreach (ListViewItem item in lv.Items)
                {
                    if (map.TryGetValue(item.ForeColor.ToArgb(), out var itemFore)) item.ForeColor = itemFore;
                }
            }

            if (c is TextBoxBase or ListBox or ListView or ComboBox or NumericUpDown && c.IsHandleCreated)
            {
                SetScrollbarTheme(c);
            }

            foreach (Control child in c.Controls)
            {
                Recolour(child, map);
            }
        }
    }

    /// <summary>The one filled button of a window (Save, Pause, OK, Close app).</summary>
    public static void Primary(Button button)
    {
        button.Tag = PrimaryTag;
        StyleButton(button);
    }

    private static readonly object PrimaryTag = new();

    private static void Style(Control c)
    {
        // Labels that asked for the system "grey text" get the dim ink instead.
        if (c.ForeColor == SystemColors.GrayText)
        {
            c.ForeColor = Ink3;
        }
        else if (c is not Form && c.ForeColor == SystemColors.ControlText)
        {
            c.ForeColor = Ink;
        }

        switch (c)
        {
            case Button b:
                StyleButton(b);
                break;
            case TextBox or ComboBox or NumericUpDown or CheckedListBox or ListBox:
                c.BackColor = Surface;
                c.ForeColor = Ink;
                if (c is TextBox t) t.BorderStyle = BorderStyle.FixedSingle;
                if (c is ListBox l) l.BorderStyle = BorderStyle.FixedSingle;
                if (c is NumericUpDown n) n.BorderStyle = BorderStyle.FixedSingle;
                if (c is ComboBox cb) cb.FlatStyle = FlatStyle.Flat;
                ThemeScrollbars(c);
                break;
            case ListView lv:
                StyleListView(lv);
                break;
            case CheckBox or RadioButton when c.Tag != NavTag:
                c.ForeColor = Ink;
                break;
        }
    }

    // ------------------------------------------------------------------ pill buttons

    /// <summary>Mouse state per button, for the owner-drawn pill (Button exposes no hover flag).</summary>
    private sealed class PillState
    {
        public bool Hover;
        public bool Down;
    }

    private static readonly ConditionalWeakTable<Button, PillState> s_pills = new();

    private static void StyleButton(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.UseVisualStyleBackColor = false;
        b.FlatAppearance.BorderSize = 0;
        b.Padding = new Padding(10, 2, 10, 2);
        b.Cursor = Cursors.Hand;
        if (s_pills.TryGetValue(b, out _))
        {
            b.Invalidate();
            return;
        }

        // WinForms can't round a button, so the whole face is painted over the flat one: parent
        // colour in the corners, a rounded fill, the text. Hover/pressed are tracked here.
        var state = new PillState();
        s_pills.Add(b, state);
        b.MouseEnter += (_, _) => { state.Hover = true; b.Invalidate(); };
        b.MouseLeave += (_, _) => { state.Hover = false; state.Down = false; b.Invalidate(); };
        b.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { state.Down = true; b.Invalidate(); } };
        b.MouseUp += (_, _) => { state.Down = false; b.Invalidate(); };
        b.EnabledChanged += (_, _) => b.Invalidate();
        b.Paint += (_, e) => PaintPill(b, state, e.Graphics);
    }

    private static void PaintPill(Button b, PillState state, Graphics g)
    {
        var p = Current;
        bool primary = b.Tag == PrimaryTag;
        Color fill, text, border;
        if (primary)
        {
            // A locked primary (pause countdown) is a dim fill: "not yet".
            fill = !b.Enabled ? p.AccentDim : state.Down ? p.AccentDown : state.Hover ? p.AccentHover : p.Accent;
            text = p.AccentInk;
            border = fill;
        }
        else
        {
            fill = state.Down ? p.AccentSoft : state.Hover ? p.Hover : p.Surface;
            text = b.Enabled ? p.Ink : p.Ink3;
            border = p.EdgeStrong;
        }

        g.Clear(b.Parent?.BackColor ?? p.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = b.DeviceDpi / 96f; // per-monitor DPI: line width follows the monitor's scale
        var r = new RectangleF(0.5f * scale, 0.5f * scale, b.Width - 1.5f * scale, b.Height - 1.5f * scale);
        using (var path = RoundedRect(r, r.Height / 2))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border, scale))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
            if (b.Focused) // keyboard focus ring (ShowFocusCues is protected; a subtle dotted ring either way)
            {
                using var ring = new Pen(p.Accent, 1.5f * scale) { DashStyle = DashStyle.Dot };
                var inner = RectangleF.Inflate(r, -2.5f * scale, -2.5f * scale);
                using var innerPath = RoundedRect(inner, inner.Height / 2);
                g.DrawPath(ring, innerPath);
            }
        }

        TextRenderer.DrawText(g, b.Text, b.Font, b.ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.HidePrefix);
    }

    /// <summary>Rounded rectangle path; radius is clamped to half the shorter side (a pill).</summary>
    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = Math.Max(1f, Math.Min(radius, Math.Min(r.Width, r.Height) / 2) * 2);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void StyleListView(ListView lv)
    {
        lv.BackColor = Surface;
        lv.ForeColor = Ink;
        lv.BorderStyle = BorderStyle.FixedSingle;
        ThemeScrollbars(lv);
        // The column header ignores BackColor; owner-draw only the header, rows draw as usual.
        lv.OwnerDraw = true;
        lv.DrawItem += (_, e) => e.DrawDefault = true;
        lv.DrawSubItem += (_, e) => e.DrawDefault = true;
        lv.DrawColumnHeader += (_, e) =>
        {
            using var back = new SolidBrush(Bg);
            using var line = new Pen(Edge);
            e.Graphics.FillRectangle(back, e.Bounds);
            e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 5);
            var text = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text, lv.Font, text, Ink2,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
    }

    /// <summary>Marks the Settings section buttons, which style themselves.</summary>
    public static readonly object NavTag = new();

    /// <summary>
    /// DWMWA_USE_IMMERSIVE_DARK_MODE (attribute 20): TRUE = dark title bar. Honoured on Windows 10
    /// 20H1+ and 11; older builds ignore it. Set explicitly both ways so a re-themed window flips.
    /// </summary>
    private static unsafe void ApplyTitleBar(Form form)
    {
        BOOL dark = Current.Dark;
        PInvoke.DwmSetWindowAttribute((HWND)form.Handle, (DWMWINDOWATTRIBUTE)20, &dark, (uint)sizeof(BOOL));
    }

    /// <summary>
    /// At Dusk, Explorer's dark visual style gives list/edit controls dark scrollbars (undocumented
    /// theme name used by Explorer itself since Win10 1809; unknown names fall back to the normal
    /// theme). In Sunroom the regular "Explorer" style.
    /// </summary>
    private static void ThemeScrollbars(Control c)
    {
        if (c.IsHandleCreated)
        {
            SetScrollbarTheme(c);
        }

        c.HandleCreated += (_, _) => SetScrollbarTheme(c);
    }

    private static void SetScrollbarTheme(Control c) =>
        PInvoke.SetWindowTheme((HWND)c.Handle, Current.Dark ? "DarkMode_Explorer" : "Explorer", null);
}
