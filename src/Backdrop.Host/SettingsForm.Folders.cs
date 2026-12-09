namespace Backdrop.Host;

/// <summary>Settings section "Folders": the 5 fixed folder tiles (widgets folder-1 … folder-5).</summary>
internal sealed partial class SettingsForm
{
    private readonly TextBox[] _folderNames = new TextBox[FolderSlot.Count];
    private readonly Label[] _folderPaths = new Label[FolderSlot.Count];
    private readonly string[] _folderPathValues = new string[FolderSlot.Count];

    private Control BuildFoldersPanel(IReadOnlyList<FolderSlot> slots)
    {
        var grid = new TableLayoutPanel { ColumnCount = 5, AutoSize = true };
        for (int i = 0; i < FolderSlot.Count; i++)
        {
            int slot = i; // captured per row
            var slotData = i < slots.Count ? slots[i] : new FolderSlot();
            _folderPathValues[i] = slotData.Path;
            _folderNames[i] = new TextBox { Text = slotData.Name, Width = 130, MaxLength = FolderSlot.MaxNameLength, PlaceholderText = "Name" };
            _folderPaths[i] = new Label
            {
                AutoSize = false,
                Width = 200,
                Height = 23,
                AutoEllipsis = true, // long paths end in "…" (WinForms then shows the full text on hover)
                TextAlign = ContentAlignment.MiddleLeft,
            };
            var browse = new Button { Text = "Browse…", AutoSize = true };
            var clear = new Button { Text = "Clear", AutoSize = true };
            browse.Click += (_, _) => BrowseFolder(slot);
            clear.Click += (_, _) => SetFolderPath(slot, "");

            grid.Controls.Add(new Label { Text = $"Folder {i + 1}", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 8, 3) });
            grid.Controls.Add(_folderNames[i]);
            grid.Controls.Add(_folderPaths[i]);
            grid.Controls.Add(browse);
            grid.Controls.Add(clear);
            SetFolderPath(i, slotData.Path);
        }

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        layout.Controls.Add(new Label { Text = "Folder tiles (each has its own icon):", AutoSize = true, Margin = new Padding(3, 3, 3, 8) });
        layout.Controls.Add(grid);
        layout.Controls.Add(new Label
        {
            Text = "Show a tile on a monitor by ticking \"Folder 1\" … \"Folder 5\" under Wallpaper. A click on a tile opens " +
                   "its folder in File Explorer. A tile without a folder shows faint; one that can't be reached right now " +
                   "(unplugged drive, network share) is greyed out.",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(3, 12, 3, 3),
            ForeColor = SystemColors.GrayText,
        });
        return layout;
    }

    private void BrowseFolder(int slot)
    {
        // WinForms on .NET 8 shows the modern (IFileDialog) folder picker here.
        using var dialog = new FolderBrowserDialog
        {
            Description = $"Folder {slot + 1}: pick its folder",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = _folderPathValues[slot],
        };
        if (dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            string oldDefault = FolderSlot.CleanName(null, _folderPathValues[slot]);
            SetFolderPath(slot, dialog.SelectedPath);
            // Name follows the folder unless the user typed their own.
            if (string.IsNullOrWhiteSpace(_folderNames[slot].Text) || _folderNames[slot].Text == oldDefault)
            {
                _folderNames[slot].Text = FolderSlot.CleanName(null, dialog.SelectedPath);
            }
        }
    }

    private void SetFolderPath(int slot, string path)
    {
        _folderPathValues[slot] = path;
        _folderPaths[slot].Text = path.Length > 0 ? path : "(no folder)";
        _folderPaths[slot].ForeColor = path.Length > 0 ? ForeColor : SystemColors.GrayText;
        if (path.Length == 0)
        {
            _folderNames[slot].Text = "";
        }
    }

    private List<FolderSlot> CollectFolders() => FolderSlot.Normalize(
        Enumerable.Range(0, FolderSlot.Count)
            .Select(i => new FolderSlot { Name = _folderNames[i].Text, Path = _folderPathValues[i] })
            .ToList());
}
