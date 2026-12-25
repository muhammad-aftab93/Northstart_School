using System.Globalization;
using EnterpriseUI.Editors.Industrial;
using TestDataGrid.Models;

namespace TestDataGrid.Services;

/// <summary>Grading rules kept in the school settings: pass and honor marks, the score-to-points curve and the assessment weights.</summary>
public static class GradingPolicy
{
    public static readonly string[] Assessments = { "Quiz", "Homework", "Exam", "Project" };
    public static readonly string[] Terms = { "Term 1", "Term 2", "Final" };

    /// <summary>The curve from score (percent) to grade points (0 to 4).</summary>
    public static ProfileCurve BuildCurve(SchoolSettings settings)
    {
        var curve = new ProfileCurve("Grade points") { MinX = 0, MaxX = 100, MinY = 0, MaxY = 4, MinPoints = 2, MaxPoints = 8, MinSpacing = 1, SnapX = 1, SnapY = 0.5 };
        var points = new List<ProfilePoint>();
        foreach (var pair in (settings.GradeCurve ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split(':');
            if (parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                points.Add(new ProfilePoint(x, y));
        }

        if (points.Count < 2) points = new List<ProfilePoint> { new(0, 0), new(50, 2), new(70, 3), new(85, 4), new(100, 4) };
        curve.SetPoints(points);
        return curve;
    }

    public static string Serialize(ProfileCurve curve) =>
        string.Join(";", curve.Points.Select(p => p.X.ToString("0.##", CultureInfo.InvariantCulture) + ":" + p.Y.ToString("0.##", CultureInfo.InvariantCulture)));

    /// <summary>Weights of the assessments per term; each column adds up to 100.</summary>
    public static CoefficientGridModel BuildWeights(SchoolSettings settings)
    {
        var model = new CoefficientGridModel(Assessments.Length, Terms.Length) { MinValue = 0, MaxValue = 100 };
        model.Deserialize(settings.AssessmentWeights);
        for (var r = 0; r < Assessments.Length; r++) model.RowLabels[r] = Assessments[r];
        for (var c = 0; c < Terms.Length; c++) model.ColumnLabels[c] = Terms[c];
        return model;
    }

    /// <summary>Weight totals per column of a weights matrix.</summary>
    public static int[] ColumnTotals(CoefficientGridModel model)
    {
        var totals = new int[model.Columns];
        for (var r = 0; r < model.Rows; r++)
            for (var c = 0; c < model.Columns; c++) totals[c] += model[r, c];
        return totals;
    }

    /// <summary>Grade points for a score on the curve in the settings.</summary>
    public static double Points(SchoolSettings settings, decimal score) => BuildCurve(settings).ValueAt((double)Math.Clamp(score, 0, 100));

    public static bool Passes(SchoolSettings settings, decimal score) => score >= settings.PassMark;
}
