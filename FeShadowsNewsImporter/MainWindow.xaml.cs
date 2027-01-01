using System.ComponentModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace FeShadowsNewsImporter;

public partial class MainWindow : Window
{
    private bool _isImporting;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "SQLite Database|*.sqlite3;*.db;*.sqlite|All Files|*.*",
            FileName = DatabasePathTextBox.Text,
        };
        if (dialog.ShowDialog(this) == true)
        {
            DatabasePathTextBox.Text = dialog.FileName;
        }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var topicUrl = TopicUrlTextBox.Text.Trim();
        var databasePath = DatabasePathTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(topicUrl))
        {
            ResultTextBox.Text = "Topic URL を入力してください。";
            return;
        }

        if (string.IsNullOrWhiteSpace(databasePath))
        {
            ResultTextBox.Text = "DB パスを入力してください。";
            return;
        }

        if (!File.Exists(databasePath))
        {
            ResultTextBox.Text = $"DB が見つかりません: {databasePath}";
            return;
        }

        _isImporting = true;
        ImportButton.IsEnabled = false;
        ImportButton.Content = "取込中...";
        BrowseButton.IsEnabled = false;
        DatabasePathTextBox.IsEnabled = false;
        TopicUrlTextBox.IsEnabled = false;
        ResultTextBox.Text = $"取込開始: {topicUrl}";
        try
        {
            await Task.Run(() => FeShadowsHtmlToDatabaseImporter.HtmlToDatabase(databasePath, [topicUrl]));
            ResultTextBox.Text = $"取込完了\nURL: {topicUrl}\nDB: {databasePath}";
        }
        catch (Exception exception)
        {
            ResultTextBox.Text = $"取込失敗\n{exception.Message}";
        }
        finally
        {
            _isImporting = false;
            ImportButton.IsEnabled = true;
            ImportButton.Content = "DB取込";
            BrowseButton.IsEnabled = true;
            DatabasePathTextBox.IsEnabled = true;
            TopicUrlTextBox.IsEnabled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_isImporting)
        {
            e.Cancel = true;
            ResultTextBox.Text = "取込中はウィンドウを閉じられません。完了するまでお待ちください。";
        }

        base.OnClosing(e);
    }
}
