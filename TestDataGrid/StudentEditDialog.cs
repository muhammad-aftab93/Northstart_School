using System.Net.Mail;
using EnterpriseUI.Grids;
using EnterpriseUI.Theming;
using EnterpriseUI.WinForms;

namespace TestDataGrid;

public sealed class StudentEditDialog : EnterpriseForm
{
    private readonly GridRowEditSession<Student> _session;
    private readonly EnterpriseInputControl _nameInput;
    private readonly EnterpriseInputControl _emailInput;
    private readonly EnterpriseValidationProvider _errors;
    private readonly List<(GridColumn Column, Control Input)> _inputs = new();

    public StudentEditDialog(GridRowEditSession<Student> session, IEnumerable<GridColumn> columns)
    {
        _session = session;
        var palette = GridPalette.FromTheme(ThemeManager.Instance.CurrentTheme);
        var surface = ColorTranslator.FromHtml(palette.Surface);
        var text = ColorTranslator.FromHtml(palette.Text);

        Text = "Edit Student";
        StartPosition = FormStartPosition.CenterParent;
        AllowResize = false;
        TitleBar.ShowIcon = false;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10f);
        BackColor = surface;
        ForeColor = text;
        var editableColumns = columns.Where(column => column.IsEditable && column is not GridCommandColumn).ToList();
        ClientSize = new Size(540, Math.Min(660, 160 + editableColumns.Count * 40) + CaptionHeight);

        var fields = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 2,
            RowCount = editableColumns.Count + 2,
            AutoScroll = true
        };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var rowIndex = 0; rowIndex < fields.RowCount; rowIndex++)
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

        TextBox AddField(string label, string value, int rowIndex, bool readOnly = false)
        {
            fields.Controls.Add(new Label
            {
                Text = label,
                AutoSize = true,
                Anchor = AnchorStyles.Left
            }, 0, rowIndex);
            var input = new TextBox
            {
                Text = value,
                ReadOnly = readOnly,
                TabStop = !readOnly,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                BackColor = ColorTranslator.FromHtml(readOnly ? palette.Alt : palette.Surface),
                ForeColor = text,
                AccessibleName = label
            };
            fields.Controls.Add(input, 1, rowIndex);
            return input;
        }

        AddField("Student ID", session.Item.Id.ToString(), 0, true);
        AddField("Address ID", session.Item.AddressId.ToString(), 1, true);
        foreach (var column in editableColumns)
        {
            var rowIndex = _inputs.Count + 2;
            var value = column.GetValue(session.Item);
            Control input;
            if (column.ColumnType == GridColumnType.Boolean)
                input = new EnterpriseCheckControl { Checked = value is true, Height = 30 };
            else if (column.ColumnType == GridColumnType.Date && value is DateTime date)
                input = new EnterpriseDateOnlyPickerControl { Value = DateOnly.FromDateTime(date), PlaceholderText = "Pick a date" };
            else if (column.ColumnType == GridColumnType.ComboBox && column.ComboItems != null)
            {
                var combo = new EnterpriseDropDownControl { Height = 34 };
                combo.SetItems(column.ComboItems.Select(item => Convert.ToString(item, System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty));
                combo.SelectedItem = Convert.ToString(value, System.Globalization.CultureInfo.CurrentCulture);
                input = combo;
            }
            else if (column.ColumnType == GridColumnType.Numeric && value is IConvertible && value is not string)
            {
                var number = Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture);
                var integral = value is int or long or short or byte;
                input = new EnterpriseSpinEditorControl { Minimum = -1_000_000_000m, Maximum = 1_000_000_000m, DecimalPlaces = integral ? 0 : 2, Increment = integral ? 1m : 0.1m, Value = number, Height = 34 };
            }
            else
                input = new EnterpriseInputControl { Text = Convert.ToString(value, System.Globalization.CultureInfo.CurrentCulture), Height = 34 };
            input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            if (input is EnterpriseInputControl themedInput) themedInput.AccessibleName = column.Title;
            else input.AccessibleName = column.Title;
            fields.Controls.Add(new Label { Text = column.Title, AutoSize = true, Anchor = AnchorStyles.Left }, 0, rowIndex);
            fields.Controls.Add(input, 1, rowIndex);
            _inputs.Add((column, input));
        }
        _nameInput = (EnterpriseInputControl)_inputs.First(input => input.Column.Field == nameof(Student.Name)).Input;
        _emailInput = (EnterpriseInputControl)_inputs.First(input => input.Column.Field == nameof(Student.Email)).Input;
        _errors = new EnterpriseValidationProvider { ContainerControl = this };

        var save = new EnterpriseButtonControl { Text = "&Save", Glyph = "\u2714", Width = 100, Height = 34, ToolTipText = "Save the student (Alt+S)" };
        var cancel = new EnterpriseButtonControl { Text = "&Cancel", Variant = EnterpriseButtonVariant.Outline, Width = 100, Height = 34, DialogResult = DialogResult.Cancel };
        save.Click += SaveClicked;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 60,
            Padding = new Padding(16, 10, 16, 10),
            FlowDirection = FlowDirection.RightToLeft
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);
        Controls.Add(fields);
        Controls.Add(buttons);
        AcceptButton = save;
        CancelButton = cancel;
        ActiveControl = _nameInput;
    }

    private void SaveClicked(object? sender, EventArgs e)
    {
        _errors.Clear();
        var name = _nameInput.Text.Trim();
        var email = _emailInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) _errors.SetError(_nameInput, "Enter a student name.");
        if (!MailAddress.TryCreate(email, out _)) _errors.SetError(_emailInput, "Enter a valid email address.");
        if (_errors.Errors.ContainsKey(_nameInput) || _errors.Errors.ContainsKey(_emailInput)) return;

        foreach (var (column, input) in _inputs)
        {
            _session.SetValue(column.Field, input switch
            {
                EnterpriseCheckControl checkbox => checkbox.Checked,
                EnterpriseDateOnlyPickerControl picker => picker.Value?.ToDateTime(TimeOnly.MinValue),
                EnterpriseDropDownControl combo => combo.SelectedItem,
                EnterpriseSpinEditorControl spin => spin.Value.ToString(System.Globalization.CultureInfo.CurrentCulture),
                EnterpriseInputControl textbox => textbox.Text.Trim(),
                _ => null
            });
        }
        if (_session.TryCommit(out var errors))
        {
            DialogResult = DialogResult.OK;
            return;
        }
        foreach (var error in errors)
        {
            var input = _inputs.FirstOrDefault(input => input.Column.Field == error.Field).Input ?? _nameInput;
            _errors.SetError(input, error.Message);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _errors?.Dispose();
        base.Dispose(disposing);
    }
}