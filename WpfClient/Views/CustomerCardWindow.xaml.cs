using System.Windows;
using System.Windows.Input;
using WpfClient.Models;

namespace WpfClient.Views;

public partial class CustomerCardWindow : Window
{
    public CustomerCardWindow(CustomerCard card)
    {
        InitializeComponent();
        DataContext = card;
    }

    /// <summary>The order the user double-clicked, to open it in the orders list.</summary>
    public OrderListItem? ChosenOrder { get; private set; }

    private void OrdersGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (OrdersGrid.SelectedItem is not OrderListItem order) return;
        ChosenOrder = order;
        DialogResult = true;
    }
}
