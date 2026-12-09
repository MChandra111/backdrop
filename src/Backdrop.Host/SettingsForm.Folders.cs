namespace Backdrop.Host;

/// <summary>Settings section "Folders": the fixed folder tiles (widgets folder-1 … folder-5). Only
/// slots whose widget is in the catalog get a row; hidden ones (manifest "hidden") keep their values.</summary>
internal sealed partial class SettingsForm
{
    private readonly TextBox?[] _folderNames = new TextBox?[FolderSlot.Count];
    private readonly Label?[] _folderPaths = new Label?[FolderSlot.Count];
    private readonly string[] _folderPathValues = new string[FolderSlot.Count];
    private List<FolderSlot> _folderOriginal = [];

    private Control BuildFoldersPanel(IReadOnlyList<FolderSlot> slots)
    {
        _folderOriginal = FolderSlot.Normalize(slots.ToList());
        var grid = new TableLayoutPanel { ColumnCount = 4, AutoSize = true };
        var shown = new List<string>();
        for (int i = 0; i < FolderSlot.Count; i++)
        {
            _folderPathValues[i] = _folderOriginal[i].Path;
            if (_catalog.Find($"{FolderSlot.WidgetPrefix}{i + 1}") is not { } manifest)
            {
                continue; // hidden slot (or widget missing from this build)
            }

            int slot = i; // captured per row
            shown.Add(manifest.Name);
            string defaultName = FolderSlot.DefaultNames[i];
            // Show the default name as a placeholder rather than text, so an untouched slot keeps
            // following the default.
            string name = _folderOriginal[i].Name;
            _folderNames[i] = new TextBox
            {
                Text = name == defaultName ? "" : name,
                PlaceholderText = defaultName,
                Width = 130,
                MaxLength = FolderSlot.MaxNameLength,
            };
            _folderPaths[i] = new Label
            {
                AutoSize = false,
                Width = 250,
                Height = 23,
                AutoEllipsis = true, // long paths end in "…" (WinForms then shows the full text on hover)
                TextAlign = ContentAlignment.MiddleLeft,
            };
            var browse = new Button { Text = "Browse…", AutoSize = true };
            var clear = new Button { Text = "Clear", AutoSize = true };
            browse.Click += (_, _) => BrowseFolder(slot);
            clear.Click += (_, _) => SetFolderPath(slot, "");

            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            buttons.Controls.AddRange([browse, clear]);
            grid.Controls.Add(new Label { Text = manifest.Name, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 8, 3) });
            grid.Controls.Add(_folderNames[i]);
            grid.Controls.Add(_folderPaths[i]);
            grid.Controls.Add(buttons);
            SetFolderPath(i, _folderPathValues[i]);
        }

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        layout.Controls.Add(new Label { Text = "Folder tiles (each has its own icon):", AutoSize = true, Margin = new Padding(3, 3, 3, 8) });
        layout.Controls.Add(grid);
        layout.Controls.Add(new Label
        {
            Text = $"Show a tile on a monitor by ticking it under Wallpaper ({string.Join(", ", shown)}). A click on a tile " +
                   "opens its folder in File Explorer. A tile without a folder shows faint; one that can't be reached right " +
                   "now (unplugged drive, network share) is greyed out.",
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(3, 12, 3, 3),
            ForeColor = SystemColors.GrayText,
        });
        return layout;
    }

    private void BrowseFolder(int slot)
    {
        // Start where that kind of folder usually lives when the slot is still empty.
        string start = _folderPathValues[slot] is { Length: > 0 } current ? current : slot switch
        {
            0 => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            1 => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            _ => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };

        // WinForms on .NET 8 shows the modern (IFileDialog) folder picker here.
        using var dialog = new FolderBrowserDialog
        {
            Description = $"{FolderSlot.DefaultNames[slot]}: pick its folder",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = start,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            SetFolderPath(slot, dialog.SelectedPath);
        }
    }

    private void SetFolderPath(int slot, string path)
    {
        _folderPathValues[slot] = path;
        if (_folderPaths[slot] is { } label)
        {
            label.Text = path.Length > 0 ? path : "(no folder)";
            label.ForeColor = path.Length > 0 ? ForeColor : SystemColors.GrayText;
        }
    }

    private List<FolderSlot> CollectFolders() => FolderSlot.Normalize(
        Enumerable.Range(0, FolderSlot.Count)
            .Select(i => new FolderSlot
            {
                Name = _folderNames[i]?.Text ?? _folderOriginal[i].Name,
                Path = _folderPathValues[i],
            })
            .ToList());
}
