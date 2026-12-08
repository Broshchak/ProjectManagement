using System.Globalization;

namespace WpfClient.Models;

/// <summary>One column of a simple dashboard bar chart.</summary>
public sealed class ChartBar
{
    /// <summary>Height in pixels of the tallest column.</summary>
    public const double MaxHeight = 120;

    public string Label { get; init; } = "";
    public string ValueLabel { get; init; } = "";
    public string ValueText { get; init; } = "";
    public double Height { get; init; }
    public double Proportion => Height / MaxHeight;
    public string Color { get; init; } = "#255C99";

    /// <summary>Scales the values so the largest one gets <see cref="MaxHeight"/>. A non-zero value always stays visible.</summary>
    public static List<ChartBar> Scale(IReadOnlyList<(string Label, decimal Value, string ValueText, string Color)> points)
    {
        decimal max = points.Count == 0 ? 0 : points.Max(point => point.Value);
        var culture = CultureInfo.GetCultureInfo(LocalizationManager.Instance.LanguageCode == "uk" ? "uk-UA" : "en-US");
        return points.Select(point => new ChartBar
        {
            Label = point.Label,
            ValueLabel = point.Value.ToString("#,0.##", culture),
            ValueText = point.ValueText,
            Color = point.Color,
            Height = max <= 0 || point.Value <= 0 ? 0 : Math.Max(3, (double)(point.Value / max) * MaxHeight)
        }).ToList();
    }
}
