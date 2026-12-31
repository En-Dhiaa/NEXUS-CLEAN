using System.Windows.Controls;
using NexusClean.App.ViewModels;

namespace NexusClean.App.Views;

public partial class DiskAnalyzerView : UserControl
{
    public DiskAnalyzerView()
    {
        InitializeComponent();
        TreeMap.NodeClicked += (_, node) =>
        {
            if (DataContext is DiskAnalyzerViewModel vm)
                vm.DrillIntoNode(node);
        };
    }
}
