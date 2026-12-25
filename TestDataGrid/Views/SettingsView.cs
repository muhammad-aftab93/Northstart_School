using System.ComponentModel;
using EnterpriseUI.Editors.Interactivity;
using EnterpriseUI.Theming;
using EnterpriseUI.WinForms;
using TestDataGrid.Models;
using TestDataGrid.Services;

namespace TestDataGrid.Views;

public sealed class ThemeNameConverter : StringConverter
{
    public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;
    public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => true;
    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) => new(ThemeManager.Instance.AvailableThemes.Select(theme => theme.Name).ToArray());
}

public sealed class AccentNameConverter : StringConverter
{
    public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;
    public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => true;
    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) => new(new[] { SchoolUi.DefaultAccent }.Concat(ThemeAccents.Swatches.Select(swatch => swatch.Name)).ToArray());
}

/// <summary>What the property inspector shows on the settings page: the theme switch and read-only facts about the data.</summary>
public sealed class WorkspacePreferences
{
    private readonly SchoolStore _store;
    private readonly SchoolSettings _settings;
    public WorkspacePreferences(SchoolStore store, SchoolSettings settings) { _store = store; _settings = settings; }

    [Category("Appearance"), DisplayName("Theme"), Description("Color theme of every screen. The change applies immediately."), TypeConverter(typeof(ThemeNameConverter))]
    public string Theme
    {
        get => _settings.Theme;
        set { ThemeManager.Instance.ApplyTheme(value); _settings.Theme = value; _store.Transaction(data => data.Settings.Theme = value); }
    }

    [Category("Appearance"), DisplayName("Accent"), Description("Accent color of every screen; \"Theme default\" keeps the theme's own color."), TypeConverter(typeof(AccentNameConverter))]
    public string Accent
    {
        get => string.IsNullOrEmpty(_settings.Accent) ? SchoolUi.DefaultAccent : _settings.Accent;
        set
        {
            var accent = value == SchoolUi.DefaultAccent ? string.Empty : value;
            ThemeManager.Instance.SetAccent(accent);
            _settings.Accent = accent;
            _store.Transaction(data => data.Settings.Accent = accent);
        }
    }

    [Category("Appearance"), DisplayName("Density"), Description("Row height of the lists: compact, comfortable or spacious.")]
    public ThemeDensity Density
    {
        get => Enum.TryParse<ThemeDensity>(_settings.Density, true, out var density) ? density : ThemeDensity.Comfortable;
        set { ThemeManager.Instance.SetDensity(value); _settings.Density = value.ToString(); _store.Transaction(data => data.Settings.Density = value.ToString()); }
    }

    [Category("Appearance"), DisplayName("Follow Windows"), Description("Switches between the light and dark variant of the theme with the Windows app mode.")]
    public bool FollowWindows
    {
        get => _settings.FollowWindows;
        set { _settings.FollowWindows = value; _store.Transaction(data => data.Settings.FollowWindows = value); SchoolUi.ApplyAppearance(_settings); }
    }

    [Category("Data"), DisplayName("Data file"), Description("Where the school records are stored."), ReadOnly(true)]
    public string DataFile => _store.FilePath;

    [Category("Data"), Description("Students on record."), ReadOnly(true)]
    public int Students => _store.Data.Students.Count;

    [Category("Data"), Description("Staff members on record."), ReadOnly(true)]
    public int Staff => _store.Data.Staff.Count;

    [Category("Data"), Description("Courses on record."), ReadOnly(true)]
    public int Courses => _store.Data.Courses.Count;

    [Category("Data"), Description("Invoices on record."), ReadOnly(true)]
    public int Invoices => _store.Data.Invoices.Count;
}

public sealed class SettingsView : UserControl
{
    private readonly SchoolStore _store;
    private readonly EnterpriseDataEntryControl _entry;
    private readonly EnterprisePropertyGridControl _preferences;
    public SettingsView(SchoolStore store)
    {
        _store = store; Dock = DockStyle.Fill; Font = SchoolUi.BodyFont;
        var settings = SchoolStore.Clone(store.Data.Settings);
        _entry = new EnterpriseDataEntryControl { Dock = DockStyle.Fill, Entity = settings, ApplyText = "Save settings", ResetText = "Reset", ColumnWidth = 300, AccessibleName = "School settings" };
        _preferences = new EnterprisePropertyGridControl { Dock = DockStyle.Fill, SelectedObject = new WorkspacePreferences(store, settings), ShowToolbar = false, AccessibleName = "Workspace preferences" };
        _entry.Applied += (_, _) => _store.Transaction(data => data.Settings = SchoolStore.Clone((SchoolSettings)_entry.Entity!));

        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58)); split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        var left = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 8, 12) };
        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 16, 12) };
        split.Controls.Add(left, 0, 0); split.Controls.Add(right, 1, 0);
        left.Controls.Add(_entry);
        left.Controls.Add(new Label { Text = "School profile", Dock = DockStyle.Top, Height = 30, Font = new Font("Segoe UI", 11f, FontStyle.Bold) });
        right.Controls.Add(_preferences);
        right.Controls.Add(new Label { Text = "Workspace", Dock = DockStyle.Top, Height = 30, Font = new Font("Segoe UI", 11f, FontStyle.Bold) });

        var toolbar = new CommandBar();
        void Command(string title, Action action) => toolbar.AddCommand(title, action);
        Command("Theme Editor", () => { using var dialog = new Dialogs.SchoolThemeDialog(); dialog.ShowDialog(FindForm()); });
        Command("Grading Policy", () =>
        {
            var policy = SchoolStore.Clone(_store.Data.Settings);
            using var dialog = new Dialogs.GradingPolicyDialog(policy);
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
            dialog.Apply();
            _store.Transaction(data =>
            {
                data.Settings.PassMark = policy.PassMark; data.Settings.HonorMark = policy.HonorMark;
                data.Settings.GradeCurve = policy.GradeCurve; data.Settings.AssessmentWeights = policy.AssessmentWeights;
            });
            SchoolUi.Toast(this, "Grading policy saved", $"Pass mark {policy.PassMark}%, honor roll {policy.HonorMark}%");
        });
        Command("Backup", () =>
        {
            using var dialog = new SaveFileDialog { Filter = "School backup|*.json", FileName = "northstar-backup.json" };
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
            using (SchoolUi.Busy(this, "Writing backup\u2026")) _store.Backup(dialog.FileName);
            SchoolUi.Toast(this, "Backup saved", Path.GetFileName(dialog.FileName), dialog.FileName);
        });
        Command("Restore", () =>
        {
            using var dialog = new OpenFileDialog { Filter = "School backup|*.json" };
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
            var model = new EnterpriseUI.Layout.EnterpriseTaskDialog { WindowTitle = "Restore Backup", MainInstruction = "Replace the current school records?", Content = $"Restoring **{Path.GetFileName(dialog.FileName)}** replaces every student, course, invoice and setting." };
            model.CommandLinks.Add(new("safe", "Back up the current records first", "Saves them beside the backup file, then restores"));
            model.CommandLinks.Add(new("direct", "Restore without a backup", "The current records are replaced and cannot be recovered"));
            using (var choice = new EnterpriseTaskDialogForm(model) { DialogIcon = MessageBoxIcon.Warning, CommonButtons = EnterpriseTaskDialogButtons.Cancel })
                choice.Execute(FindForm());
            if (model.SelectedCommandId == null) return;
            {
                using (SchoolUi.Busy(this, "Restoring backup\u2026"))
                {
                    if (model.SelectedCommandId == "safe") _store.Backup(Path.Combine(Path.GetDirectoryName(dialog.FileName)!, "before-restore-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"));
                    _store.Restore(dialog.FileName);
                }
                SchoolUi.ApplyAppearance(_store.Data.Settings);
                var fresh = SchoolStore.Clone(_store.Data.Settings);
                _entry.Entity = fresh;
                _preferences.SelectedObject = new WorkspacePreferences(_store, fresh);
                SchoolUi.Window(this)?.Notify("Backup restored", "The school records were replaced by the backup.", NotificationSeverity.Success, null);
            }
        });
        Command("Open Data Folder", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetDirectoryName(_store.FilePath)!) { UseShellExecute = true }));
        Controls.Add(split); Controls.Add(toolbar); Controls.Add(SchoolUi.Heading("School Settings")); SchoolUi.Apply(this);
    }

    public EnterpriseDataEntryControl Entry => _entry;
    public EnterprisePropertyGridControl Preferences => _preferences;
}
