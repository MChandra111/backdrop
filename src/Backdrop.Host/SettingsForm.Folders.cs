namespace Backdrop.Host;

/// <summary>Settings section "Folders": each monitor's folder tiles (the "folders" widget).</summary>
internal sealed partial class SettingsForm
{
    // Working copy: monitor id → entries in display order. Applied on Save only.
    private readonly Dictionary<string, List<FolderShortcut>> _folders = new(StringComparer.OrdinalIgnoreCase);
    private ComboBox _folderMonitor = null!;
    private ListBox _folderList = null!;
    private Button _folderAdd = null!;

    private Control BuildFoldersPanel()
    {
        _folderMonitor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 520 };
        _folderList = new ListBox { IntegralHeight = false, Width = 520, Height = 220, HorizontalScrollbar = true };
        _folderMonitor.SelectedIndexChanged += (_, _) => ShowFolders(0);

        _folderAdd = FolderButton("Add folder…", AddFolder);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        buttons.Controls.AddRange([
            _folderAdd,
            FolderButton("Rename…", RenameFolder),
            FolderButton("Move up", () => MoveFolder(-1)),
            FolderButton("Move down", () => MoveFolder(+1)),
            FolderButton("Remove", RemoveFolder),
        ]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        layout.Controls.Add(new Label { Text = "Folder tiles on:", AutoSize = true, Margin = new Padding(3, 3, 3, 4) });
        layout.Controls.Add(_folderMonitor);
        layout.Controls.Add(_folderList);
        layout.Controls.Add(buttons);
        layout.Controls.Add(new Label
        {
            Text = "Shown by the \"Folders\" widget (tick it under Wallpaper for this monitor). A click on a tile opens the " +
                   "folder in File Explorer. Folders that can't be reached right now (unplugged drive, network share) are greyed out.",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(3, 12, 3, 3),
            ForeColor = SystemColors.GrayText,
        });
        return layout;

        static Button FolderButton(string text, Action onClick)
        {
            var b = new Button { Text = text, AutoSize = true };
            b.Click += (_, _) => onClick();
            return b;
        }
    }

    private void PopulateFolderMonitors(IReadOnlyList<MonitorInfo> monitors)
    {
        string? current = (_folderMonitor.SelectedItem as Entry)?.Id;
        _folderMonitor.Items.Clear();
        foreach (var m in monitors)
        {
            if (!_folders.ContainsKey(m.Id))
            {
                // Copies, so editing here never touches the live config before Save.
                _folders[m.Id] = (_config.FindLayout(m.Id)?.Folders ?? [])
                    .Select(f => new FolderShortcut { Id = f.Id, Name = f.Name, Path = f.Path })
                    .ToList();
            }

            _folderMonitor.Items.Add(new Entry(m.Id, m.Describe()));
        }

        int index = _folderMonitor.Items.Cast<Entry>().ToList().FindIndex(e => e.Id == current);
        if (_folderMonitor.Items.Count > 0)
        {
            _folderMonitor.SelectedIndex = Math.Max(index, 0);
        }
    }

    private List<FolderShortcut>? CurrentFolders =>
        _folderMonitor.SelectedItem is Entry e ? _folders[e.Id] : null;

    /// <summary>Refill the list for the selected monitor and select row <paramref name="select"/>.</summary>
    private void ShowFolders(int select)
    {
        _folderList.Items.Clear();
        var folders = CurrentFolders ?? [];
        foreach (var f in folders)
        {
            _folderList.Items.Add($"{f.Name}   —   {f.Path}");
        }

        if (folders.Count > 0)
        {
            _folderList.SelectedIndex = Math.Clamp(select, 0, folders.Count - 1);
        }

        _folderAdd.Enabled = folders.Count < FolderShortcut.MaxPerMonitor;
    }

    private void AddFolder()
    {
        if (CurrentFolders is not { } folders || folders.Count >= FolderShortcut.MaxPerMonitor)
        {
            return;
        }

        // The modern Vista-style folder picker (WinForms uses IFileDialog under the hood on .NET 8).
        using var dialog = new FolderBrowserDialog
        {
            Description = "Pick a folder to show as a tile",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            return;
        }

        folders.Add(FolderShortcut.Create(dialog.SelectedPath));
        ShowFolders(folders.Count - 1);
    }

    private void RenameFolder()
    {
        if (CurrentFolders is not { } folders || _folderList.SelectedIndex is not (>= 0 and var i) || i >= folders.Count)
        {
            return;
        }

        using var prompt = new PromptForm("Tile name", folders[i].Name);
        if (prompt.ShowDialog(this) == DialogResult.OK && prompt.Result is { } name)
        {
            folders[i].Name = FolderShortcut.CleanName(name, folders[i].Path);
            ShowFolders(i);
        }
    }

    private void MoveFolder(int delta)
    {
        if (CurrentFolders is not { } folders || _folderList.SelectedIndex is not (>= 0 and var i))
        {
            return;
        }

        int j = i + delta;
        if (j < 0 || j >= folders.Count)
        {
            return;
        }

        (folders[i], folders[j]) = (folders[j], folders[i]);
        ShowFolders(j);
    }

    private void RemoveFolder()
    {
        if (CurrentFolders is not { } folders || _folderList.SelectedIndex is not (>= 0 and var i) || i >= folders.Count)
        {
            return;
        }

        folders.RemoveAt(i);
        ShowFolders(i);
    }

    /// <summary>Only monitors whose list changed, so an untouched monitor never gets a layout created.</summary>
    private Dictionary<string, List<FolderShortcut>> CollectFolders()
    {
        var result = new Dictionary<string, List<FolderShortcut>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (monitorId, folders) in _folders)
        {
            var saved = _config.FindLayout(monitorId)?.Folders ?? [];
            bool same = saved.Count == folders.Count && saved.Zip(folders).All(p =>
                p.First.Id == p.Second.Id && p.First.Name == p.Second.Name && p.First.Path == p.Second.Path);
            if (!same)
            {
                result[monitorId] = folders;
            }
        }

        return result;
    }
}
