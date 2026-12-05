using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;
using WpfClient.Models;

namespace WpfClient.Services;

/// <summary>Saves table data as a CSV file that Excel opens with a double-click.</summary>
internal static class CsvFile
{
    /// <summary>Asks where to save, then writes the file. Returns false when the user cancels.</summary>
    public static bool Save(string fileName, IReadOnlyList<string> headers, IEnumerable<IEnumerable<object?>> rows)
    {
        var dialog = new SaveFileDialog
        {
            Title = LocalizationManager.Instance["CsvSaveTitle"], Filter = "CSV (*.csv)|*.csv",
            FileName = fileName, AddExtension = true, DefaultExt = ".csv"
        };
        if (dialog.ShowDialog() != true) return false;

        // Excel splits columns by the Windows list separator (";" with a Ukrainian locale) and needs the BOM to read UTF-8.
        File.WriteAllText(dialog.FileName, Build(headers, rows, CultureInfo.CurrentCulture), new UTF8Encoding(true));
        return true;
    }

    public static string Build(IReadOnlyList<string> headers, IEnumerable<IEnumerable<object?>> rows, CultureInfo culture)
    {
        string separator = culture.TextInfo.ListSeparator;
        var text = new StringBuilder();
        text.AppendLine(string.Join(separator, headers.Select(header => Cell(header, separator))));
        foreach (var row in rows)
            text.AppendLine(string.Join(separator, row.Select(value => value switch
            {
                null => "",
                // Numbers stay plain so Excel can sum them.
                decimal or int or long or double => Convert.ToString(value, culture)!,
                _ => Cell(Convert.ToString(value, culture) ?? "", separator)
            })));
        return text.ToString();
    }

    private static string Cell(string value, string separator)
    {
        // A text cell starting with = + - @ would run as a formula in Excel (CSV injection).
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return value.Contains(separator) || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }
}
