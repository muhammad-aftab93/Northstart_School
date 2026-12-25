using EnterpriseUI.Editors.Industrial;
using EnterpriseUI.WinForms;
using TestDataGrid.Models;
using TestDataGrid.Services;
using TestDataGrid.Views;

namespace TestDataGrid.Dialogs;

/// <summary>Edits the grading policy: pass and honor marks, the score-to-points curve and the weight of each assessment per term.</summary>
public sealed class GradingPolicyDialog : EnterpriseForm
{
    private readonly EnterpriseValueBoxControl _pass = new() { Caption = "Pass mark", CaptionWidth = 110, Unit = "%", Minimum = 0, Maximum = 100, Precision = 0, Width = 260, Height = 32, ShowRangeGraph = true, GrabChange = true, AccessibleName = "Pass mark" };
    private readonly EnterpriseValueBoxControl _honor = new() { Caption = "Honor roll", CaptionWidth = 110, Unit = "%", Minimum = 0, Maximum = 100, Precision = 0, Width = 260, Height = 32, ShowRangeGraph = true, GrabChange = true, AccessibleName = "Honor roll mark" };
    private readonly EnterpriseProfileEditorControl _curve = new() { Dock = DockStyle.Fill, Title = "Grade points by score", AccessibleName = "Grade point curve" };
    private readonly EnterpriseCoefficientGridControl _weights = new() { Dock = DockStyle.Fill, ShowSetBar = true, AccessibleName = "Assessment weights" };
    private readonly Label _status = new() { TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
    private readonly EnterpriseButtonControl _save = new() { Text = "&Save policy", Width = 140, Height = 36, DialogResult = DialogResult.OK };
    private readonly SchoolSettings _settings;

    public GradingPolicyDialog(SchoolSettings settings)
    {
        _settings = settings;
        Text = "Grading policy";
        ClientSize = new Size(1040, 640 + CaptionHeight);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterParent;
        Font = SchoolUi.BodyFont;

        var profile = GradingPolicy.BuildCurve(settings);
        _curve.Profiles.XAxis.Title = "Score"; _curve.Profiles.XAxis.Unit = "%"; _curve.Profiles.XAxis.Maximum = 100; _curve.Profiles.XAxis.LabelStep = 10; _curve.Profiles.XAxis.MinorStep = 5;
        _curve.Profiles.YAxis.Title = "Points"; _curve.Profiles.YAxis.Unit = string.Empty; _curve.Profiles.YAxis.Minimum = 0; _curve.Profiles.YAxis.Maximum = 4; _curve.Profiles.YAxis.LabelStep = 1; _curve.Profiles.YAxis.MinorStep = 0.5;
        _curve.Profiles.Add(profile);
        _curve.LevelStep = 0.5;
        _curve.GetStyle(0).Fill = true;

        _weights.Model = GradingPolicy.BuildWeights(settings);
        _weights.Model.MinValue = 0; _weights.Model.MaxValue = 100;
        _weights.SetValueBox.Maximum = 100;

        _pass.Value = settings.PassMark; _pass.ReferenceValue = settings.PassMark;
        _honor.Value = settings.HonorMark; _honor.ReferenceValue = settings.HonorMark;

        var marks = new Panel { Dock = DockStyle.Top, Height = 84, Padding = new Padding(16, 12, 8, 0) };
        _pass.Location = new Point(16, 12); _honor.Location = new Point(16, 48);
        marks.Controls.Add(_pass); marks.Controls.Add(_honor);
        var left = new Panel { Dock = DockStyle.Left, Width = 520, Padding = new Padding(8, 0, 8, 8) };
        left.Controls.Add(_curve); left.Controls.Add(marks);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 16, 8) };
        right.Controls.Add(_weights);
        right.Controls.Add(new Label { Text = "Weight of each assessment (each term adds up to 100)", Dock = DockStyle.Top, Height = 40, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 11f, FontStyle.Bold) });

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 60 };
        var cancel = new EnterpriseButtonControl { Text = "Cancel", Variant = EnterpriseButtonVariant.Outline, Width = 110, Height = 36, DialogResult = DialogResult.Cancel };
        _status.Padding = new Padding(16, 0, 0, 0);
        footer.Controls.Add(cancel); footer.Controls.Add(_save); footer.Controls.Add(_status);
        void PlaceButtons()
        {
            _save.Location = new Point(footer.Width - 16 - _save.Width, 12);
            cancel.Location = new Point(_save.Left - 8 - cancel.Width, 12);
            _status.SetBounds(0, 0, Math.Max(10, cancel.Left - 8), footer.Height);
        }

        footer.Resize += (_, _) => PlaceButtons();

        Controls.Add(right); Controls.Add(left); Controls.Add(footer);
        PlaceButtons();
        AcceptButton = _save; CancelButton = cancel;
        _pass.ValueChanged += (_, _) => Revalidate();
        _honor.ValueChanged += (_, _) => Revalidate();
        _curve.CurveEdited += (_, _) => Revalidate();
        _weights.Model.Changed += (_, _) => Revalidate();
        Revalidate();
        SchoolUi.Apply(this);
    }

    /// <summary>Writes the edited policy into the settings object given to the constructor.</summary>
    public void Apply()
    {
        _settings.PassMark = (int)_pass.Value;
        _settings.HonorMark = (int)_honor.Value;
        _settings.GradeCurve = GradingPolicy.Serialize(_curve.Profiles.Curves[0]);
        _settings.AssessmentWeights = _weights.Model.Serialize();
    }

    /// <summary>The problems that block saving, or an empty list.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (_honor.Value < _pass.Value) problems.Add("The honor roll mark must not be below the pass mark.");
        problems.AddRange(_curve.Profiles.Curves[0].Validate());
        var totals = GradingPolicy.ColumnTotals(_weights.Model);
        for (var c = 0; c < totals.Length; c++)
            if (totals[c] != 100) problems.Add($"{GradingPolicy.Terms[c]} weights add up to {totals[c]}, not 100.");
        return problems;
    }

    private void Revalidate()
    {
        var problems = Problems();
        _save.Enabled = problems.Count == 0;
        _status.Text = problems.Count == 0 ? "The policy is valid." : problems[0];
        _status.ForeColor = problems.Count == 0 ? SchoolUi.Text : Color.Firebrick;
    }
}
