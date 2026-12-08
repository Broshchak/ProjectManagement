using System.Windows;
using System.Windows.Controls;

namespace WpfClient.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
        ChartLayout.SizeChanged += (_, e) =>
        {
            bool stacked = e.NewSize.Width < 960;
            if (stacked == (Grid.GetRow(CategoryCard) == 1)) return;

            CategoryColumn.Width = stacked ? new GridLength(0) : new GridLength(322);
            Grid.SetColumn(CategoryCard, stacked ? 0 : 1);
            Grid.SetRow(CategoryCard, stacked ? 1 : 0);
            DailySalesCard.Margin = stacked ? new Thickness(0, 0, 0, 12) : new Thickness(0, 0, 12, 0);
        };
    }
}
