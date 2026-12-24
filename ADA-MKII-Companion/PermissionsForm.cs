using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Companion;

/// <summary>Where the owner of this PC decides what ADA may do with it.</summary>
public sealed class PermissionsForm : Form
{
    private readonly CompanionSettingsFile _settings;
    private readonly CheckedListBox _apps = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly ListBox _folders = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Dictionary<string, ComboBox> _permissions = [];
    private readonly CheckBox _autoStart = new() { Text = "Start when I sign in to Windows", AutoSize = true };

    public PermissionsForm(CompanionSettingsFile settings, IReadOnlyList<InstalledApp> installed)
    {
        _settings = settings;

        Text = "What ADA can do on this PC";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 560);
        MinimumSize = new Size(640, 480);
        StartPosition = FormStartPosition.CenterScreen;

        FillApps(installed);

        foreach (var (name, path) in settings.Current.Folders)
        {
            _folders.Items.Add(new Entry(name, path, $"{name}  ({path})"));
        }

        _autoStart.Checked = WindowsDesktop.StartsWithWindows;

        var addApp = MakeButton("Add a program…", AddProgram);
        var addFolder = MakeButton("Add a folder…", AddFolder);
        var removeFolder = MakeButton("Remove folder", RemoveFolder);
        var save = MakeButton("Save", Save);
        var cancel = MakeButton("Cancel", Close);
        AcceptButton = save;
        CancelButton = cancel;

        var left = MakeColumn();
        AddFixed(left, MakeHeading("Apps ADA can open"));
        AddFilling(left, _apps);
        AddFixed(left, MakeButtons(addApp));

        var right = MakeColumn();
        AddFixed(right, MakeHeading("Actions"));
        AddFixed(right, MakePermissions());
        AddFixed(right, MakeHeading("Folders ADA can look in"));
        AddFilling(right, _folders);
        AddFixed(right, MakeButtons(addFolder, removeFolder));

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(12) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(left, 0, 0);
        root.Controls.Add(right, 1, 0);
        root.Controls.Add(_autoStart, 0, 1);

        var closing = MakeButtons(cancel, save);
        closing.FlowDirection = FlowDirection.RightToLeft;
        closing.Dock = DockStyle.Fill;
        root.Controls.Add(closing, 1, 1);
        Controls.Add(root);
    }

    private void FillApps(IReadOnlyList<InstalledApp> installed)
    {
        // What is already allowed comes first, so it can be found and unticked.
        foreach (var (name, target) in _settings.Current.Apps)
        {
            _apps.Items.Add(new Entry(name, target, name), isChecked: true);
        }

        foreach (var app in installed.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (app.Name.Length > 0 && !HasApp(app.Name))
            {
                _apps.Items.Add(new Entry(app.Name, app.Target, app.Name), isChecked: false);
            }
        }
    }

    private bool HasApp(string name) =>
        _apps.Items.Cast<Entry>().Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    private TableLayoutPanel MakePermissions()
    {
        var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        foreach (var action in PcActions.All)
        {
            var choice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, AccessibleName = Label(action) };
            choice.Items.AddRange(["Never", "Ask me first"]);

            // Risky actions do not offer it, rather than offering it and ignoring it.
            if (!PcActions.AlwaysAsks(action))
            {
                choice.Items.Add("Allow");
            }

            choice.SelectedIndex = (int)_settings.Current.Effective(action);
            _permissions[action] = choice;

            table.Controls.Add(new Label { Text = Label(action), AutoSize = true, Anchor = AnchorStyles.Left });
            table.Controls.Add(choice);
        }

        return table;
    }

    private static string Label(string action) => action switch
    {
        PcActions.OpenApp => "Open the apps ticked here",
        PcActions.Media => "Play, pause and change volume",
        PcActions.FindFiles => "Search file names",
        PcActions.Lock => "Lock the PC",
        PcActions.LookAtScreen => "Look at the screen",
        PcActions.OpenFile => "Open a file",
        PcActions.OpenWebsite => "Open a website",
        PcActions.Sleep => "Put the PC to sleep",
        PcActions.Restart => "Restart the PC",
        PcActions.ShutDown => "Shut down the PC",
        _ => action,
    };

    private void AddProgram()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Choose a program",
            Filter = "Programs and shortcuts|*.exe;*.lnk",
            DereferenceLinks = false,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var name = Path.GetFileNameWithoutExtension(dialog.FileName);

        if (HasApp(name))
        {
            MessageBox.Show(this, $"\"{name}\" is already in the list.", Text);
            return;
        }

        _apps.Items.Insert(0, new Entry(name, dialog.FileName, name));
        _apps.SetItemChecked(0, true);
    }

    private void AddFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose a folder ADA can look in", UseDescriptionForTitle = true };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        // A slash separates the folder from the rest of a path, so "D:\" needs another name.
        var name = Path.GetFileName(dialog.SelectedPath.TrimEnd('\\'));
        name = name.Length > 0 && !name.Contains(':', StringComparison.Ordinal) ? name : $"Drive {dialog.SelectedPath[0]}";

        if (_folders.Items.Cast<Entry>().Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, $"A folder called \"{name}\" is already in the list.", Text);
            return;
        }

        _folders.Items.Add(new Entry(name, dialog.SelectedPath, $"{name}  ({dialog.SelectedPath})"));
    }

    private void RemoveFolder()
    {
        if (_folders.SelectedIndex >= 0)
        {
            _folders.Items.RemoveAt(_folders.SelectedIndex);
        }
    }

    private void Save()
    {
        _settings.Save(_settings.Current with
        {
            Apps = _apps.CheckedItems.Cast<Entry>().ToDictionary(e => e.Name, e => e.Target),
            Folders = _folders.Items.Cast<Entry>().ToDictionary(e => e.Name, e => e.Target),
            Permissions = _permissions.ToDictionary(p => p.Key, p => (PcAccess)p.Value.SelectedIndex),
        });

        WindowsDesktop.StartsWithWindows = _autoStart.Checked;
        DialogResult = DialogResult.OK;
        Close();
    }

    private static TableLayoutPanel MakeColumn() => new() { Dock = DockStyle.Fill, ColumnCount = 1 };

    private static void AddFixed(TableLayoutPanel column, Control control)
    {
        column.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        column.Controls.Add(control);
    }

    private static void AddFilling(TableLayoutPanel column, Control control)
    {
        column.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        column.Controls.Add(control);
    }

    private Label MakeHeading(string text) =>
        new() { Text = text, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 8, 3, 4) };

    private static Button MakeButton(string text, Action onClick)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += (_, _) => onClick();
        return button;
    }

    private static FlowLayoutPanel MakeButtons(params Control[] buttons)
    {
        var panel = new FlowLayoutPanel { AutoSize = true };
        panel.Controls.AddRange(buttons);
        return panel;
    }

    private sealed record Entry(string Name, string Target, string Display)
    {
        public override string ToString() => Display;
    }
}
