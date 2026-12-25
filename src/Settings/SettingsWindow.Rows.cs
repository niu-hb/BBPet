using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BBPet;

// Mouse handling shared by the pages: reordering the pet and device lists, and scrolling.
public partial class SettingsWindow
{
    private ListBox? dragList;
    private object? dragRow;
    private Point dragStart;

    private void RecordDrag(object sender, MouseButtonEventArgs e)
    {
        dragList = (ListBox)sender;
        dragStart = e.GetPosition(dragList);
        // Dragging inside a text box selects text. Buttons and drop-down lists only react to clicks.
        dragRow = FindParent<TextBox>(e.OriginalSource) is null && FindParent<Button>(e.OriginalSource) is null &&
            FindParent<ComboBox>(e.OriginalSource) is null && FindParent<ComboBoxItem>(e.OriginalSource) is null
            ? FindParent<ListBoxItem>(e.OriginalSource)?.DataContext : null;
    }

    private void StartDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || dragRow is null || dragList != sender)
            return;
        var delta = e.GetPosition(dragList) - dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        try { DragDrop.DoDragDrop(dragList, new DataObject(nameof(dragRow), ""), DragDropEffects.Move); }
        finally { dragRow = null; }
    }

    private void Reorder(object sender, DragEventArgs e)
    {
        if (dragRow is null || dragList != sender || FindParent<ListBoxItem>(e.OriginalSource)?.DataContext is not { } target)
            return;
        MoveRow(dragList, dragList.Items.IndexOf(dragRow), dragList.Items.IndexOf(target));
        e.Handled = true;
    }

    private void MoveRowUp(object sender, RoutedEventArgs e) => MoveRowBy(sender, -1);
    private void MoveRowDown(object sender, RoutedEventArgs e) => MoveRowBy(sender, 1);

    private void MoveRowBy(object button, int offset)
    {
        if (FindParent<ListBoxItem>(button) is not { } row || ItemsControl.ItemsControlFromItemContainer(row) is not ListBox list)
            return;
        int from = list.Items.IndexOf(row.DataContext);
        MoveRow(list, from, from + offset);
    }

    private void MoveRow(ListBox list, int from, int to)
    {
        if (from < 0 || to < 0 || to >= list.Items.Count || from == to)
            return;
        if (list == Order)
            deviceChoices.Move(from, to);
        else
            rotationChoices.Move(from, to);
        list.SelectedIndex = to;
        // Moving recreates the row. Focus it so that keyboard users and the page follow it.
        list.UpdateLayout();
        (list.ItemContainerGenerator.ContainerFromIndex(to) as ListBoxItem)?.Focus();
    }

    // A focused drop-down would change its value when the user only wants to scroll the page.
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (FindParent<ComboBox>(e.OriginalSource) is not { IsDropDownOpen: false, Parent: UIElement container })
            return;
        e.Handled = true;
        container.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private static T? FindParent<T>(object source) where T : DependencyObject
    {
        var element = source as DependencyObject;
        while (element is not null and not T)
            element = element is System.Windows.Media.Visual
                ? System.Windows.Media.VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        return element as T;
    }
}
