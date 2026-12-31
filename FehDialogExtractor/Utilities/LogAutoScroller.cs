using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FehDialogExtractor.Utilities
{
    internal sealed class LogAutoScroller
    {
        private readonly ListBox _listBox;
        private bool _scrollPending;

        internal LogAutoScroller(ListBox listBox)
        {
            _listBox = listBox;
            ((INotifyCollectionChanged)_listBox.Items).CollectionChanged += Items_CollectionChanged;
            _listBox.IsVisibleChanged += ListBox_IsVisibleChanged;
        }

        private void Items_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Remove)
                QueueScrollToEnd();
        }

        private void ListBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_listBox.IsVisible)
                QueueScrollToEnd();
        }

        private void QueueScrollToEnd()
        {
            if (_scrollPending)
                return;

            _scrollPending = true;
            _listBox.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _scrollPending = false;
                if (!_listBox.IsVisible || _listBox.Items.Count == 0)
                    return;

                var scrollViewer = FindScrollViewer(_listBox)
                    ?? throw new InvalidOperationException("The log list does not contain a ScrollViewer.");
                scrollViewer.ScrollToEnd();
            }));
        }

        private static ScrollViewer? FindScrollViewer(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is ScrollViewer scrollViewer)
                    return scrollViewer;

                var descendant = FindScrollViewer(child);
                if (descendant != null)
                    return descendant;
            }

            return null;
        }
    }
}
