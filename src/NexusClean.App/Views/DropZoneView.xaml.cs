using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexusClean.App.ViewModels;

namespace NexusClean.App.Views;

public partial class DropZoneView : UserControl
{
    public DropZoneView() => InitializeComponent();

    private void DropTarget_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropTarget.Background = new SolidColorBrush(Color.FromArgb(0x36, 0x36, 0xCF, 0xFF));
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void DropTarget_DragLeave(object sender, DragEventArgs e)
    {
        DropTarget.Background = new SolidColorBrush(Color.FromArgb(0x16, 0x36, 0xCF, 0xFF));
    }

    private async void DropTarget_Drop(object sender, DragEventArgs e)
    {
        DropTarget.Background = new SolidColorBrush(Color.FromArgb(0x16, 0x36, 0xCF, 0xFF));
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            DataContext is DropZoneViewModel vm)
        {
            await vm.AddDroppedPathsAsync(files);
        }
    }
}
