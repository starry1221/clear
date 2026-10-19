using System.Windows;

namespace DiskCleaner;

public partial class DetailDialog : Window
{
    private readonly PathDetail _detail;

    public DetailDialog(PathDetail detail)
    {
        InitializeComponent();
        _detail = detail;
        DataContext = detail;
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_detail.FullPath);
        }
        catch { }
    }

    private void BtnOpen_Click(object sender, RoutedEventArgs e)
    {
        var target = string.IsNullOrWhiteSpace(_detail.OpenPath) ? _detail.FullPath : _detail.OpenPath;
        PathUtil.OpenLocation(target, _detail.IsFolder);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
