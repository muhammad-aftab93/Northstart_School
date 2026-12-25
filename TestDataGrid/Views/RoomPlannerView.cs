using System.Text.Json;
using EnterpriseUI.Editors.Industrial;
using EnterpriseUI.WinForms;
using TestDataGrid.Services;

namespace TestDataGrid.Views;

/// <summary>
/// Desk layout of each classroom on the loading table: drag, resize and nudge desks, and see at once whether the room seats the largest class
/// that is scheduled in it. Layouts are saved in the school settings.
/// </summary>
public sealed class RoomPlannerView : UserControl
{
    private const double RoomWidth = 6000, RoomLength = 8000, DeskWidth = 700, DeskLength = 500;
    private readonly SchoolStore _store;
    private readonly EnterpriseItemSliderControl _rooms = new() { Dock = DockStyle.Top, Height = 52, ItemSize = 90, AccessibleName = "Room" };
    private readonly EnterpriseLoadingTableControl _table = new() { Dock = DockStyle.Fill, AutoScan = false, ShowSensors = false, ShowZones = false, AccessibleName = "Classroom desk layout" };
    private readonly EnterpriseInfoGroupControl _info = new() { Dock = DockStyle.Top, Height = 190 };
    private readonly EnterpriseStatusLampControl _lamp = new() { Dock = DockStyle.Top, Height = 34 };
    private readonly EnterpriseValueBoxControl _deskWidth = new() { Caption = "Desk width", CaptionWidth = 96, Unit = "mm", Minimum = 300, Maximum = 3000, Value = DeskWidth, Dock = DockStyle.Top, Height = 32, GrabChange = true, AccessibleName = "Desk width" };
    private readonly EnterpriseValueBoxControl _deskLength = new() { Caption = "Desk depth", CaptionWidth = 96, Unit = "mm", Minimum = 300, Maximum = 3000, Value = DeskLength, Dock = DockStyle.Top, Height = 32, GrabChange = true, AccessibleName = "Desk depth" };
    private Dictionary<string, double[][]> _layouts;
    private string _room = string.Empty;
    private bool _loading;

    public RoomPlannerView(SchoolStore store)
    {
        _store = store;
        Dock = DockStyle.Fill;
        Font = SchoolUi.BodyFont;
        _layouts = ReadLayouts(store.Data.Settings.RoomLayouts);
        _table.SetMachineSize(RoomWidth, RoomLength);
        _info.Init("Room");
        _info.Layout = InfoGroupLayout.Rows;

        var roomNames = store.Data.Lessons.Select(item => item.Room).Where(room => !string.IsNullOrWhiteSpace(room)).Distinct().OrderBy(room => room).ToList();
        _rooms.SetItems(roomNames.Count == 0 ? new[] { "Room" } : roomNames, 0);
        _rooms.SelectedIndexChanged += (_, _) => ShowRoom(_rooms.SelectedItem ?? string.Empty);

        var side = new Panel { Dock = DockStyle.Right, Width = 330, Padding = new Padding(10, 0, 16, 10) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 84, WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
        buttons.Controls.Add(Button("Add desk", AddDesk));
        buttons.Controls.Add(Button("Remove desk", () => _table.RemoveSelected()));
        buttons.Controls.Add(Button("Fit class", FitClass));
        buttons.Controls.Add(Button("Clear room", () => { _table.ClearItems(); Save(); UpdateInfo(); }));
        // Docked to the top: the last control added is shown first.
        side.Controls.Add(buttons);
        side.Controls.Add(_deskLength);
        side.Controls.Add(_deskWidth);
        side.Controls.Add(_lamp);
        side.Controls.Add(_info);

        var note = new Label { Text = "Drag a desk, drag its edge arrows to resize it, or use the arrow keys (Shift for 1 mm). The lamp compares desks with the largest class scheduled here.", Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(20, 4, 20, 0), ForeColor = Color.Gray };
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 8, 4, 8) };
        body.Controls.Add(_table);

        Controls.Add(body);
        Controls.Add(side);
        Controls.Add(note);
        Controls.Add(_rooms);
        Controls.Add(SchoolUi.Heading("Room Planner"));

        _table.ItemChanged += (_, _) => { if (!_loading) { Save(); UpdateInfo(); } };
        _table.ItemRemoved += (_, _) => { if (!_loading) { Save(); UpdateInfo(); } };
        ShowRoom(_rooms.SelectedItem ?? string.Empty);
        SchoolUi.Apply(this);
    }

    public EnterpriseLoadingTableControl Table => _table;
    public EnterpriseItemSliderControl Rooms => _rooms;
    public EnterpriseStatusLampControl Lamp => _lamp;
    public EnterpriseInfoGroupControl Info => _info;

    private static EnterpriseButtonControl Button(string text, Action action)
    {
        var button = new EnterpriseButtonControl { Text = text, Variant = EnterpriseButtonVariant.Outline, Width = 148, Height = 34, Margin = new Padding(0, 0, 6, 6), AccessibleName = text };
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Seats the largest class scheduled in the room needs.</summary>
    public int SeatsNeeded(string room)
    {
        var data = _store.Data;
        var courses = data.Lessons.Where(item => item.Room == room).Select(item => item.CourseId).Distinct();
        return courses.Select(id => data.Enrollments.Count(item => item.CourseId == id && item.Status == "Enrolled")).DefaultIfEmpty(0).Max();
    }

    private void ShowRoom(string room)
    {
        _room = room;
        _loading = true;
        try
        {
            _table.ClearItems();
            if (_layouts.TryGetValue(room, out var desks))
            {
                foreach (var desk in desks.Where(item => item.Length == 4))
                {
                    var item = _table.AddItem(desk[2], desk[3]);
                    _table.Model.Move(item, desk[0], desk[1]);
                }
            }

            _table.Model.Select(null);
        }
        finally { _loading = false; }
        UpdateInfo();
    }

    private void AddDesk()
    {
        _table.AddItem(_deskWidth.Value, _deskLength.Value);
        Save();
        UpdateInfo();
    }

    /// <summary>Replaces the room's desks with exactly as many as the largest class needs, in even rows.</summary>
    private void FitClass()
    {
        var needed = Math.Max(1, SeatsNeeded(_room));
        var width = _deskWidth.Value;
        var length = _deskLength.Value;
        var gapX = 150.0;
        var columns = Math.Max(1, (int)((RoomWidth - gapX) / (width + gapX)));
        var rows = (int)Math.Ceiling(needed / (double)columns);
        var gapY = Math.Clamp((RoomLength - 600 - rows * length) / Math.Max(1, rows), 80, 300);
        _loading = true;
        try
        {
            _table.ClearItems();
            for (var i = 0; i < needed; i++)
            {
                var row = i / columns;
                var column = i % columns;
                var item = _table.AddItem(width, length);
                _table.Model.Move(item, gapX + column * (width + gapX), 400 + row * (length + gapY));
            }

            _table.Model.Select(null);
        }
        finally { _loading = false; }
        Save();
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        var model = _table.Model;
        var needed = SeatsNeeded(_room);
        var lessons = _store.Data.Lessons.Count(item => item.Room == _room);
        var area = model.Items.Sum(item => item.Width * item.Length);
        var free = 100 - area / (RoomWidth * RoomLength) * 100;
        var largest = _store.Data.Lessons.Where(item => item.Room == _room).Select(item => item.CourseId).Distinct()
            .Select(id => (Course: _store.Data.Courses.FirstOrDefault(c => c.Id == id), Count: _store.Data.Enrollments.Count(e => e.CourseId == id && e.Status == "Enrolled")))
            .OrderByDescending(item => item.Count).FirstOrDefault();
        _info.Init(string.IsNullOrEmpty(_room) ? "Room" : _room);
        _info.AddRow("Desks", model.Items.Count.ToString());
        _info.AddRow("Seats needed", needed.ToString());
        _info.AddRow("Largest class", largest.Course?.Code ?? "-");
        _info.AddRow("Lessons booked", lessons.ToString());
        _info.AddRow("Free floor", $"{free:0}", "%");
        var ok = model.Items.Count >= needed;
        _lamp.ActiveColor = ok ? Color.SeaGreen : Color.Firebrick;
        _lamp.IsLit = true;
        _lamp.Text = ok ? "Enough desks" : $"{needed - model.Items.Count} desk(s) missing";
    }

    private void Save()
    {
        if (string.IsNullOrEmpty(_room)) return;
        _layouts[_room] = _table.Model.Items.Select(item => new[] { item.X, item.Y, item.Width, item.Length }).ToArray();
        var json = JsonSerializer.Serialize(_layouts);
        _store.Transaction(data => data.Settings.RoomLayouts = json);
    }

    private static Dictionary<string, double[][]> ReadLayouts(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, double[][]>();
        try { return JsonSerializer.Deserialize<Dictionary<string, double[][]>>(json) ?? new Dictionary<string, double[][]>(); }
        catch (JsonException) { return new Dictionary<string, double[][]>(); }
    }
}
