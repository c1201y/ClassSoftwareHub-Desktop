using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>新建或重命名收藏夹的小弹窗。</summary>
public sealed partial class DictionaryFolderDialog : ContentDialog
{
    public string FolderName => (NameBox.Text ?? "").Trim();

    /// <summary>回车确认时 Hide() 返回 None，用这个标记与「取消」区分。</summary>
    public bool ConfirmedByEnter { get; private set; }

    public DictionaryFolderDialog(string title, string hint, string initial = "")
    {
        InitializeComponent();
        Title = title;
        HintText.Text = hint;
        NameBox.Text = initial;
        Loaded += (_, _) =>
        {
            NameBox.Focus(FocusState.Programmatic);
            NameBox.SelectAll();
        };
    }

    private void NameBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && FolderName.Length > 0)
        {
            ConfirmedByEnter = true;
            Hide();
        }
    }
}
