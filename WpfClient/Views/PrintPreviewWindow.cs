using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfClient.Models;

namespace WpfClient.Views;

/// <summary>
/// Shows pages before printing. The Windows 11 print dialog cannot preview WPF documents
/// ("This app doesn't support print preview"), so the app shows its own preview first.
/// </summary>
internal sealed class PrintPreviewWindow : Window
{
    /// <summary>A4 paper in WPF units (1/96 inch).</summary>
    public static readonly Size A4 = new(793.7, 1122.5);

    private PrintPreviewWindow(FixedDocument document, string title)
    {
        var text = LocalizationManager.Instance;
        Title = title;
        Width = 900;
        Height = 1000;
        Background = Brushes.WhiteSmoke;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
            ?? Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsVisible);

        var viewer = new DocumentViewer { Document = document };
        var print = new Button { Content = text["Print"], Command = ApplicationCommands.Print, IsDefault = true, Width = 120, Margin = new(0, 0, 8, 0) };
        var cancel = new Button { Content = text["Cancel"], IsCancel = true, Width = 120 };
        foreach (var button in new[] { print, cancel })
            if (TryFindResource("ActionButtonStyle") is Style style) button.Style = style;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(12) };
        buttons.Children.Add(print);
        buttons.Children.Add(cancel);
        var layout = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(viewer);
        Content = layout;

        // Both our button and the viewer's own toolbar Print button continue to the printer dialog.
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Print, (_, _) => DialogResult = true));
        Loaded += (_, _) =>
        {
            viewer.FitToWidth();
            // The pages are images, so the viewer's text search would never find anything.
            if (viewer.Template.FindName("PART_FindToolBarHost", viewer) is UIElement find) find.Visibility = Visibility.Collapsed;
        };
    }

    /// <summary>Shows the pages; true when the user chose Print.</summary>
    public static bool Confirm(DocumentPaginator pages, string title)
    {
        // Each page is drawn into an image (twice the screen resolution, so text stays sharp when zoomed).
        // Simpler than an XPS copy, which on .NET cannot reload its embedded fonts.
        var document = new FixedDocument();
        pages.ComputePageCount();
        for (int index = 0; index < pages.PageCount; index++)
        {
            using var page = pages.GetPage(index);
            var size = page.Size;
            var bitmap = new RenderTargetBitmap((int)(size.Width * 2), (int)(size.Height * 2), 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(page.Visual);
            bitmap.Freeze();
            var fixedPage = new FixedPage { Width = size.Width, Height = size.Height, Background = Brushes.White };
            fixedPage.Children.Add(new Image { Source = bitmap, Width = size.Width, Height = size.Height });
            document.Pages.Add(new PageContent { Child = fixedPage });
        }
        return new PrintPreviewWindow(document, title).ShowDialog() == true;
    }
}
