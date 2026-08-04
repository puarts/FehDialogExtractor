using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FehDialogExtractor
{
    public partial class MainWindow : Window
    {
        private string _currentImagePath;
        private System.Windows.Controls.Image? _previewImage;
        private WebView2? _webViewControl;
        private TabControl? _ocrSettingRoot;
        private Border? _webViewHostOcr;
        private Border? _webViewHostCapture;
        private MainViewModel _viewModel;
        private double _imageScale = 1.0;
        private double _lastExpandedLogHeight = 100;
        private const double MinImageScale = 0.1;
        private const double MaxImageScale = 5.0;
        private const double CollapsedLogHeight = 32;

        public MainWindow()
        {
            // テーマ初期化（OS の設定に従う）
            //ThemeManager.Initialize(followOs: true);

            _viewModel = new MainViewModel();
            InitializeComponent();

            // Set DataContext for bindings
            DataContext = _viewModel;
            ApplyWindowPlacementFromSettings();

            // listen for viewmodel changes (reset zoom when image changes)
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;

            // Resolve controls by name instead of relying on generated fields
            _previewImage = FindName("PreviewImage") as System.Windows.Controls.Image;
            _webViewControl = FindName("webView") as WebView2;
            _ocrSettingRoot = FindName("OcrSettingRoot") as TabControl;
            _webViewHostOcr = FindName("WebViewHostOcr") as Border;
            _webViewHostCapture = FindName("WebViewHostCapture") as Border;
            if (_ocrSettingRoot != null)
            {
                var maxTabIndex = Math.Max(0, _ocrSettingRoot.Items.Count - 1);
                _ocrSettingRoot.SelectedIndex = Math.Min(_viewModel.SelectedOcrSettingTabIndex, maxTabIndex);
                _ocrSettingRoot.SelectionChanged += OcrSettingRoot_SelectionChanged;
            }
            MoveSharedWebViewToActiveTab();

            // Wire up title bar and window buttons (avoid XAML event references)
            var titleBar = FindName("TitleBar") as Border;
            if (titleBar != null)
                titleBar.MouseDown += TitleBar_MouseDown;

            var minBtn = FindName("MinimizeButton") as Button;
            if (minBtn != null)
                minBtn.Click += MinimizeButton_Click;

            var maxBtn = FindName("MaximizeButton") as Button;
            if (maxBtn != null)
                maxBtn.Click += MaximizeButton_Click;

            var closeBtn = FindName("CloseButton") as Button;
            if (closeBtn != null)
                closeBtn.Click += CloseButton_Click;

            // If a preview image was loaded in the view model, reflect it into the UI
            if (_viewModel.PreviewImage != null && _previewImage != null)
                _previewImage.Source = _viewModel.PreviewImage;

            // ensure preview image has a scale transform
            if (_previewImage != null)
            {
                _previewImage.LayoutTransform = new ScaleTransform(_imageScale, _imageScale);
            }

            ((INotifyCollectionChanged)_viewModel.Logs).CollectionChanged += Logs_CollectionChanged;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
        }

        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            SaveWindowPlacementToSettings();
            _viewModel.SelectedOcrSettingTabIndex = _ocrSettingRoot?.SelectedIndex ?? 0;
            _viewModel.SaveUserSettings();
        }

        private void ApplyWindowPlacementFromSettings()
        {
            if (_viewModel.MainWindowWidth.HasValue && _viewModel.MainWindowWidth.Value > 0)
            {
                Width = _viewModel.MainWindowWidth.Value;
            }

            if (_viewModel.MainWindowHeight.HasValue && _viewModel.MainWindowHeight.Value > 0)
            {
                Height = _viewModel.MainWindowHeight.Value;
            }

            if (_viewModel.MainWindowLeft.HasValue)
            {
                Left = _viewModel.MainWindowLeft.Value;
            }

            if (_viewModel.MainWindowTop.HasValue)
            {
                Top = _viewModel.MainWindowTop.Value;
            }

            if (_viewModel.IsMainWindowMaximized == true)
            {
                WindowState = WindowState.Maximized;
            }
        }

        private void SaveWindowPlacementToSettings()
        {
            var bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            if (bounds.Width > 0 && bounds.Height > 0)
            {
                _viewModel.MainWindowLeft = bounds.Left;
                _viewModel.MainWindowTop = bounds.Top;
                _viewModel.MainWindowWidth = bounds.Width;
                _viewModel.MainWindowHeight = bounds.Height;
            }

            _viewModel.IsMainWindowMaximized = WindowState == WindowState.Maximized;
        }

        private void LogExpander_Collapsed(object sender, RoutedEventArgs e)
        {
            var currentHeight = RootLayout.RowDefinitions[2].ActualHeight;
            if (currentHeight > CollapsedLogHeight)
            {
                _lastExpandedLogHeight = currentHeight;
            }

            ResizeLogAreaAndWindow(CollapsedLogHeight);
        }

        private void LogExpander_Expanded(object sender, RoutedEventArgs e)
        {
            ResizeLogAreaAndWindow(Math.Max(100, _lastExpandedLogHeight));
        }

        private void ResizeLogAreaAndWindow(double targetLogHeight)
        {
            if (RootLayout.RowDefinitions.Count < 3)
                return;

            var logRow = RootLayout.RowDefinitions[2];
            var oldHeight = logRow.ActualHeight;
            logRow.Height = new GridLength(targetLogHeight);

            if (WindowState == WindowState.Normal)
            {
                var delta = targetLogHeight - oldHeight;
                if (Math.Abs(delta) > 0.5)
                {
                    Height = Math.Max(MinHeight, Height + delta);
                }
            }
        }

        private void PreviewImage_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl))
            {
                // Zoom relative to wheel delta
                var deltaSteps = e.Delta / 120.0; // standard wheel delta
                var zoomFactor = Math.Pow(1.1, deltaSteps);
                _imageScale *= zoomFactor;
                _imageScale = Math.Max(MinImageScale, Math.Min(MaxImageScale, _imageScale));

                if (_previewImage == null)
                    _previewImage = FindName("PreviewImage") as System.Windows.Controls.Image;

                if (_previewImage != null)
                {
                    if (!(_previewImage.LayoutTransform is ScaleTransform st))
                    {
                        st = new ScaleTransform(_imageScale, _imageScale);
                        _previewImage.RenderTransform = st;
                        _previewImage.RenderTransformOrigin = new Point(0.5, 0.5);
                    }
                    else
                    {
                        st.ScaleX = _imageScale;
                        st.ScaleY = _imageScale;
                    }
                }

                // prevent scrolling when zooming
                e.Handled = true;
            }
        }

        private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.PreviewImage))
            {
                Dispatcher.Invoke(() => ResetImageScale());
            }
        }

        private void ResetImageScale()
        {
            _imageScale = 1.0;
            if (_previewImage == null)
                _previewImage = FindName("PreviewImage") as System.Windows.Controls.Image;
            if (_previewImage != null)
            {
                _previewImage.RenderTransformOrigin = new Point(0.5, 0.5);
                _previewImage.RenderTransform = new ScaleTransform(_imageScale, _imageScale);
            }
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            //_viewModel.UrlText = "https://www.youtube.com/watch?v=M4tG0AuhgRM";
            MoveSharedWebViewToActiveTab();
            await _viewModel.NavigateToUrlAsync(webView, _viewModel.UrlText);
        }

        private void OcrSettingRoot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;

            if (!ReferenceEquals(e.Source, _ocrSettingRoot))
                return;

            _viewModel.SelectedOcrSettingTabIndex = _ocrSettingRoot?.SelectedIndex ?? 0;
            MoveSharedWebViewToActiveTab();
        }

        private void MoveSharedWebViewToActiveTab()
        {
            if (_webViewControl == null)
                return;

            var selectedIndex = _ocrSettingRoot?.SelectedIndex ?? 0;
            var targetHost = selectedIndex == 1 ? _webViewHostCapture : _webViewHostOcr;
            if (targetHost == null)
                return;

            if (_webViewControl.Parent is Border currentHost && currentHost == targetHost)
                return;

            if (_webViewControl.Parent is Border previousHost)
            {
                previousHost.Child = null;
            }

            targetHost.Child = _webViewControl;
        }

        private void Logs_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (LogView.Items.Count > 0)
                    LogView.ScrollIntoView(LogView.Items[LogView.Items.Count - 1]);
            }));
        }

        // (theme switching removed)

        // Title bar drag and double-click to maximize
        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                if (e.ClickCount == 2)
                {
                    ToggleWindowState();
                }
                else
                {
                    try { DragMove(); } catch { }
                }
            }
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleWindowState();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ToggleWindowState()
        {
            WindowState = (WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
        }

        private void PreviewImage_PreviewDragOver(object sender, DragEventArgs e)
        {
            // Allow copy if a file with image extension is dragged
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    var ext = System.IO.Path.GetExtension(files[0])?.ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".tif" || ext == ".tiff")
                    {
                        e.Effects = DragDropEffects.Copy;
                        e.Handled = true; // only mark handled when we accept the drag
                        return;
                    }
                }
            }

            // for other drags do not mark handled so other controls (GridSplitter etc.) receive mouse input
            e.Effects = DragDropEffects.None;
        }

        private async void PreviewImage_PreviewDrop(object sender, DragEventArgs e)
        {
            try
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0)
                    {
                        var path = files[0];
                        // Validate extension
                        var ext = System.IO.Path.GetExtension(path)?.ToLowerInvariant();
                        if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".tif" || ext == ".tiff")
                        {
                            _viewModel.LoadImage(path);
                            _currentImagePath = path;

                            _viewModel.WriteLog($"OCR開始: {System.IO.Path.GetFileName(path)}");
                            var ocrService = new OcrService();
                            var extractedText = await Task.Run(() => ocrService.ExtractTextFromImageSnippingToolOcr(path));
                            _viewModel.ExtractedText = extractedText ?? string.Empty;
                            _viewModel.WriteLog($"OCR完了: {System.IO.Path.GetFileName(path)}");

                            e.Handled = true;
                            return;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Failed to load dropped image: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            // if not handled (not an image), leave unhandled so other controls can process the drop
        }
    }
}