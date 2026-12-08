using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace Backdrop.Host;

/// <summary>
/// The Phase 7 "Instrument" look for the WinForms windows (Settings, pause dialog, prompt, block
/// overlay). Colours mirror the CSS design tokens in wwwroot/dashboard.css — keep the two in step.
/// WinForms has no CSS, so <see cref="Apply"/> walks a control tree once and colours each control
/// by type; containers keep theming controls added later (Settings builds editors on the fly).
/// </summary>
internal static class Theme
{
    // Mirrors of the CSS tokens (opaque versions: WinForms controls can't blend over a background).
    public static readonly Color Bg = Color.FromArgb(18, 20, 22);          // --card-solid
    public static readonly Color Surface = Color.FromArgb(28, 31, 34);     // inputs, list backgrounds
    public static readonly Color Hover = Color.FromArgb(40, 44, 48);       // --fill-3 over Bg
    public static readonly Color Edge = Color.FromArgb(62, 65, 68);        // --card-edge
    public static readonly Color EdgeStrong = Color.FromArgb(92, 95, 98);  // --edge-strong
    public static readonly Color Ink = Color.FromArgb(238, 240, 242);      // --ink-1
    public static readonly Color Ink2 = Color.FromArgb(172, 175, 178);     // --ink-2
    public static readonly Color Ink3 = Color.FromArgb(112, 115, 118);     // --ink-3
    public static readonly Color Accent = Color.FromArgb(255, 106, 43);    // --accent
    public static readonly Color AccentInk = Color.FromArgb(26, 8, 0);     // --accent-ink
    public static readonly Color AccentDim = Color.FromArgb(92, 48, 30);   // accent at ~30% over Bg

    /// <summary>Text font. Segoe UI: the dashboard's bundled woff2 fonts can't be used by GDI.</summary>
    public static Font Ui(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style);

    /// <summary>Numbers / labels font, standing in for JetBrains Mono (Consolas ships with Windows).</summary>
    public static Font Num(float size, FontStyle style = FontStyle.Regular) => new("Consolas", size, style);

    /// <summary>Dark title bar + dark colours for a whole window.</summary>
    public static void ApplyWindow(Form form)
    {
        form.BackColor = Bg;
        form.ForeColor = Ink;
        if (form.IsHandleCreated)
        {
            UseDarkTitleBar(form);
        }

        form.HandleCreated += (_, _) => UseDarkTitleBar(form);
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
                DarkScrollbars(c);
                break;
            case ListView lv:
                StyleListView(lv);
                break;
            case CheckBox or RadioButton when c.Tag != NavTag:
                c.ForeColor = Ink;
                break;
        }
    }

    private static void StyleButton(Button b)
    {
        bool primary = b.Tag == PrimaryTag;
        b.FlatStyle = FlatStyle.Flat;
        b.UseVisualStyleBackColor = false;
        b.BackColor = primary ? Accent : Surface;
        b.ForeColor = primary ? AccentInk : Ink;
        b.FlatAppearance.BorderColor = primary ? Accent : EdgeStrong;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(255, 130, 75) : Hover;
        b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(230, 90, 30) : AccentDim;
        b.Padding = new Padding(8, 2, 8, 2);
        b.Cursor = Cursors.Hand;
        // Flat buttons grey out their text when disabled but keep the fill; dim the fill too so a
        // locked primary button (pause countdown) reads as "not yet".
        b.EnabledChanged -= OnButtonEnabledChanged;
        b.EnabledChanged += OnButtonEnabledChanged;
        OnButtonEnabledChanged(b, EventArgs.Empty);
    }

    private static void OnButtonEnabledChanged(object? sender, EventArgs e)
    {
        if (sender is Button b && b.Tag == PrimaryTag)
        {
            b.BackColor = b.Enabled ? Accent : AccentDim;
            b.FlatAppearance.BorderColor = b.BackColor;
        }
    }

    private static void StyleListView(ListView lv)
    {
        lv.BackColor = Surface;
        lv.ForeColor = Ink;
        lv.BorderStyle = BorderStyle.FixedSingle;
        DarkScrollbars(lv);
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
    /// Ask DWM for the dark title bar. Attribute 20 (DWMWA_USE_IMMERSIVE_DARK_MODE) is honoured on
    /// Windows 10 20H1+ and Windows 11; older builds ignore it and keep the light bar.
    /// </summary>
    private static unsafe void UseDarkTitleBar(Form form)
    {
        BOOL on = true;
        PInvoke.DwmSetWindowAttribute((HWND)form.Handle, (DWMWINDOWATTRIBUTE)20, &on, (uint)sizeof(BOOL));
    }

    /// <summary>
    /// Explorer's dark visual style gives list/edit controls dark scrollbars (undocumented theme
    /// name, used by Explorer itself since Win10 1809; unknown names fall back to the normal theme).
    /// </summary>
    private static void DarkScrollbars(Control c)
    {
        if (c.IsHandleCreated)
        {
            PInvoke.SetWindowTheme((HWND)c.Handle, "DarkMode_Explorer", null);
        }

        c.HandleCreated += (_, _) => PInvoke.SetWindowTheme((HWND)c.Handle, "DarkMode_Explorer", null);
    }
}
