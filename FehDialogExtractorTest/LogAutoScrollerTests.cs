using FehDialogExtractor.Utilities;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FehDialogExtractorTest
{
    [TestClass]
    public class LogAutoScrollerTests
    {
        [STATestMethod]
        public void NewLogsAndReopeningLogAreaScrollToEnd()
        {
            var logs = new ObservableCollection<string>(Enumerable.Range(0, 30).Select(i => $"Log {i}"));
            var list = CreateList(logs);
            var expander = new Expander { IsExpanded = true, Content = list };
            var window = CreateWindow(expander);
            try
            {
                window.Show();
                ProcessDispatcher();
                var scrollViewer = FindScrollViewer(list);
                AssertAtEnd(scrollViewer);

                scrollViewer.ScrollToTop();
                ProcessDispatcher();
                Assert.AreEqual(0, scrollViewer.VerticalOffset);
                logs.Add("Newest log");
                ProcessDispatcher();
                AssertAtEnd(scrollViewer);

                expander.IsExpanded = false;
                ProcessDispatcher();
                logs.Add("Log while collapsed");
                ProcessDispatcher();
                expander.IsExpanded = true;
                ProcessDispatcher();
                AssertAtEnd(scrollViewer);
            }
            finally
            {
                window.Close();
            }
        }

        [STATestMethod]
        public void MultilineLastLogScrollsToItsEnd()
        {
            var logs = new ObservableCollection<string>();
            var list = CreateList(logs);
            var window = CreateWindow(list);
            try
            {
                window.Show();
                ProcessDispatcher();
                logs.Add(string.Join(Environment.NewLine, Enumerable.Range(0, 40).Select(i => $"Line {i}")));
                ProcessDispatcher();
                AssertAtEnd(FindScrollViewer(list));
            }
            finally
            {
                window.Close();
            }
        }

        private static ListBox CreateList(ObservableCollection<string> logs)
        {
            var list = new ListBox { ItemsSource = logs };
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
            new LogAutoScroller(list);
            return list;
        }

        private static Window CreateWindow(UIElement content) => new()
        {
            Width = 300,
            Height = 200,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = content
        };

        private static void ProcessDispatcher()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        private static void AssertAtEnd(ScrollViewer scrollViewer)
        {
            Assert.IsGreaterThan(0, scrollViewer.ScrollableHeight, "The test must have scrollable content.");
            Assert.AreEqual(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset, 0.1);
        }

        private static ScrollViewer FindScrollViewer(DependencyObject parent) =>
            FindScrollViewerOrNull(parent) ?? throw new AssertFailedException("The list has no ScrollViewer.");

        private static ScrollViewer? FindScrollViewerOrNull(DependencyObject parent)
        {
            if (parent is ScrollViewer scrollViewer)
                return scrollViewer;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var descendant = FindScrollViewerOrNull(VisualTreeHelper.GetChild(parent, i));
                if (descendant != null)
                    return descendant;
            }
            return null;
        }
    }
}
