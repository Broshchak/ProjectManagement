using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfClient.Models;
using WpfClient.ViewModels;

namespace WpfClient.Views;

public partial class KanbanView : UserControl
{
    private const string DragFormat = "Orders.KanbanMove";
    private FrameworkElement? _pressedCard;
    private Point _pressPosition;
    private Point _grabOffset;
    private int _gesture;
    private KanbanMove? _drag;
    private KanbanColumn? _droppedColumn;
    private long _lastScroll;

    public KanbanView()
    {
        InitializeComponent();
        Unloaded += (_, _) => CancelPress();
    }

    private void BoardMousePressed(object sender, MouseButtonEventArgs e) => CancelPress();
    private void BoardMouseReleased(object sender, MouseButtonEventArgs e) => CancelPress();

    private void CancelPress()
    {
        _gesture++;
        _pressedCard = null;
    }

    private void CardMousePressed(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: OrderListItem order } card ||
            DataContext is not MainViewModel vm || !vm.CanPrepareKanbanMove(order) || FromInteractiveControl(e.OriginalSource, card))
            return;
        _pressedCard = card;
        _pressPosition = e.GetPosition(this);
        _grabOffset = e.GetPosition(card);
    }

    private async void BoardMouseMoved(object sender, MouseEventArgs e)
    {
        if (_drag is not null || e.LeftButton != MouseButtonState.Pressed ||
            _pressedCard is not { DataContext: OrderListItem order } card || DataContext is not MainViewModel vm)
            return;
        Point current = e.GetPosition(this);
        if (Math.Abs(current.X - _pressPosition.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _pressPosition.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        _pressedCard = null;
        int gesture = _gesture;
        var move = await vm.PrepareKanbanMoveAsync(order);
        if (move is null) return;

        try
        {
            if (gesture != _gesture || !IsLoaded || !IsMouseOver || Mouse.LeftButton != MouseButtonState.Pressed ||
                !ReferenceEquals(DataContext, vm) || !move.Actions.Any(action => vm.CanDropKanbanMove(move, action.TargetStatus)))
                return;
            _drag = move;
            _droppedColumn = null;
            var highlighted = vm.KanbanColumns.Where(column => vm.CanDropKanbanMove(move, column.Status)).ToArray();
            foreach (var column in highlighted) column.IsDropTarget = true;
            DragDropEffects result;
            var layer = AdornerLayer.GetAdornerLayer(this);
            var ghost = new CardGhost(this, card, _grabOffset);
            layer?.Add(ghost);
            card.GiveFeedback += ghost.Follow;
            card.Opacity = 0.4;
            vm.IsDraggingCard = true;
            try { result = DragDrop.DoDragDrop(card, new DataObject(DragFormat, "1"), DragDropEffects.Move); }
            finally
            {
                vm.IsDraggingCard = false;
                card.Opacity = 1;
                card.GiveFeedback -= ghost.Follow;
                layer?.Remove(ghost);
                foreach (var column in highlighted) column.IsDropTarget = false;
                _drag = null;
            }

            if (result != DragDropEffects.Move || _droppedColumn is not { } target || !vm.CanDropKanbanMove(move, target.Status)) return;
            var actions = move.Actions.Where(action => action.TargetStatus == target.Status).ToArray();
            var action = actions[0];
            string? comment = null;
            if (actions.Length > 1 || action.RequiresComment)
            {
                var dialog = new KanbanMoveWindow(target.Title, actions) { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true || dialog.SelectedAction is not { } chosen) return;
                action = chosen;
                comment = dialog.Comment;
            }

            await vm.ExecuteKanbanMoveAsync(move, target.Status, action, comment);
        }
        finally
        {
            vm.CancelKanbanMove(move);
        }
    }

    private void ColumnDragOver(object sender, DragEventArgs e) =>
        SetDropEffect(sender, e, dropped: false);

    private void ColumnDropped(object sender, DragEventArgs e) =>
        SetDropEffect(sender, e, dropped: true);

    private void SetDropEffect(object sender, DragEventArgs e, bool dropped)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (_drag is not { } move || !e.Data.GetDataPresent(DragFormat, autoConvert: false) ||
            sender is not FrameworkElement { DataContext: KanbanColumn { IsDropTarget: true } column } ||
            DataContext is not MainViewModel vm || !vm.CanDropKanbanMove(move, column.Status))
            return;
        e.Effects = DragDropEffects.Move;
        if (dropped) _droppedColumn = column;
    }

    private void BoardDragOver(object sender, DragEventArgs e)
    {
        if (_drag is null || sender is not ScrollViewer viewer || viewer.ScrollableWidth <= 0) return;
        var x = e.GetPosition(viewer).X;
        int direction = x < 36 ? -1 : x > viewer.ViewportWidth - 36 ? 1 : 0;
        long now = Environment.TickCount64;
        if (direction != 0 && now - _lastScroll >= 60)
        {
            _lastScroll = now;
            viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + direction * 34);
        }
    }

    private static bool FromInteractiveControl(object source, FrameworkElement card)
    {
        for (var element = source as DependencyObject; element is not null && element != card;)
        {
            if (element is ButtonBase or TextBoxBase or Selector or Thumb) return true;
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return false;
    }

    // A see-through copy of the dragged card that follows the mouse. The mouse API is silent during DoDragDrop,
    // so the position comes from the Win32 cursor on every GiveFeedback.
    private sealed class CardGhost : Adorner
    {
        private readonly Brush _snapshot;
        private readonly Size _size;
        private readonly Point _grabOffset;
        private Point _cursor;

        public CardGhost(UIElement board, FrameworkElement card, Point grabOffset) : base(board)
        {
            IsHitTestVisible = false;
            _size = new Size(card.ActualWidth, card.ActualHeight);
            _grabOffset = grabOffset;
            _cursor = card.TranslatePoint(grabOffset, board);
            var dpi = VisualTreeHelper.GetDpi(card);
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(_size.Width * dpi.DpiScaleX),
                (int)Math.Ceiling(_size.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var copy = new DrawingVisual();
            using (var context = copy.RenderOpen()) context.DrawRectangle(new VisualBrush(card), null, new Rect(_size));
            bitmap.Render(copy);
            _snapshot = new ImageBrush(bitmap) { Opacity = 0.85 };
            _snapshot.Freeze();
        }

        public void Follow(object sender, GiveFeedbackEventArgs e)
        {
            if (!GetCursorPos(out var screen)) return;
            _cursor = AdornedElement.PointFromScreen(new Point(screen.X, screen.Y));
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing) =>
            drawing.DrawRectangle(_snapshot, null, new Rect(new Point(_cursor.X - _grabOffset.X, _cursor.Y - _grabOffset.Y), _size));

        private record struct CursorPoint(int X, int Y);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetCursorPos(out CursorPoint point);
    }
}
