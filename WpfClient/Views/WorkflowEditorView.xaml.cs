using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WpfClient.ViewModels;
using Forms = System.Windows.Forms;

namespace WpfClient.Views;

public partial class WorkflowEditorView : UserControl
{
    public WorkflowEditorView() => InitializeComponent();

    private void ChooseColor(object sender, RoutedEventArgs e)
    {
        if (DataContext is not WorkflowEditorViewModel { IsReady: true, SelectedState: { } state } editor ||
            Window.GetWindow(this) is not { } owner)
            return;

        var current = state.ColorPreview.Color;
        using var dialog = new Forms.ColorDialog { FullOpen = true };
        if (current.A != 0)
            dialog.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);

        if (dialog.ShowDialog(new DialogOwner(new WindowInteropHelper(owner).Handle)) != Forms.DialogResult.OK ||
            DataContext != editor || !editor.IsReady || editor.SelectedState != state)
            return;

        var selected = dialog.Color;
        string hex = $"#{selected.R:X2}{selected.G:X2}{selected.B:X2}";
        if (!string.Equals(state.Color, hex, StringComparison.OrdinalIgnoreCase))
            state.Color = hex;
    }

    private sealed record DialogOwner(nint Handle) : Forms.IWin32Window;
}
