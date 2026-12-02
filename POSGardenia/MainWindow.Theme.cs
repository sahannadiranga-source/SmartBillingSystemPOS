using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace POSGardenia
{
    // The look of the program (colours, buttons, tabs, tables: Themes/Modern.xaml). The only code is a short
    // fade-and-slide when a page is opened, so switching tabs feels smooth.
    public partial class MainWindow
    {
        private void InitModernLook()
        {
            // Every tab control (the main one and the Inventory / Management ones) tells us when its page changes.
            AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(OnPageSwitched));

            // A table that has nothing (more) to scroll lets the mouse wheel move the page behind it.
            PreviewMouseWheel += TableWheelPassesToPage;
        }

        // A table's own scroller always takes the mouse wheel, even when it has nothing to scroll: the page then
        // seemed stuck while the pointer was over a table. Here the wheel goes on to the page (the scroller
        // around the table) when the table cannot scroll further in that direction.
        private void TableWheelPassesToPage(object sender, MouseWheelEventArgs e)
        {
            try
            {
                if (e.OriginalSource is not DependencyObject source)
                    return;

                DataGrid? grid = null;
                for (DependencyObject? node = source; node != null; node = GetParent(node))
                {
                    if (node is DataGrid found)
                    {
                        grid = found;
                        break;
                    }
                }

                if (grid == null)
                    return;

                var inner = FindScroller(grid);

                // Shift + wheel, or a wheel over a table that is wider than it is tall to scroll: the table moves sideways
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                if (inner != null && inner.ScrollableWidth > 0 && (shift || inner.ScrollableHeight <= 0))
                {
                    e.Handled = true;
                    inner.ScrollToHorizontalOffset(inner.HorizontalOffset - e.Delta);
                    return;
                }

                bool canScroll = inner != null && inner.ScrollableHeight > 0 &&
                    (e.Delta > 0 ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight);
                if (canScroll)
                    return;

                ScrollViewer? page = null;
                for (DependencyObject? node = GetParent(grid); node != null; node = GetParent(node))
                {
                    if (node is ScrollViewer outer)
                    {
                        page = outer;
                        break;
                    }
                }

                if (page == null)
                    return;

                e.Handled = true;
                page.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = grid
                });
            }
            catch
            {
                // looks only: the wheel just behaves as before
            }
        }

        private static DependencyObject? GetParent(DependencyObject node) =>
            node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);

        private static ScrollViewer? FindScroller(DependencyObject parent)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is ScrollViewer viewer)
                    return viewer;

                var deeper = FindScroller(child);
                if (deeper != null)
                    return deeper;
            }

            return null;
        }

        private void OnPageSwitched(object sender, SelectionChangedEventArgs e)
        {
            // Combo boxes and grids inside the pages raise the same event; only react to tab controls.
            if (e.OriginalSource is not TabControl tabs)
                return;

            try
            {
                if (tabs.Template?.FindName("PART_SelectedContentHost", tabs) is not ContentPresenter page)
                    return;

                var slide = new TranslateTransform(0, 10);
                page.RenderTransform = slide;

                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var duration = TimeSpan.FromMilliseconds(180);

                page.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
                slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, duration) { EasingFunction = ease });
            }
            catch
            {
                // looks only: never stop a tab from opening
            }
        }
    }
}
