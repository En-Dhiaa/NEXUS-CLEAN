using System.Windows;

namespace NexusClean.App.Controls;

public partial class ConfirmationDialog : Window
{
    public ConfirmationDialog(
        string title,
        string message,
        string? impactDetails = null,
        string? warningBanner = null,
        bool isDestructive = false,
        bool requireExplicitAck = false,
        string? ackLabel = null)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        Owner = System.Windows.Application.Current?.MainWindow;
        if (Owner != null) FlowDirection = Owner.FlowDirection;

        if (!string.IsNullOrWhiteSpace(impactDetails))
        {
            ImpactBox.Visibility = Visibility.Visible;
            ImpactText.Text = impactDetails;
        }
        if (!string.IsNullOrWhiteSpace(warningBanner))
        {
            WarningBanner.Visibility = Visibility.Visible;
            WarningText.Text = warningBanner;
        }
        if (isDestructive)
        {
            ConfirmBtn.Style = (Style)FindResource("DangerButton");
        }
        if (requireExplicitAck)
        {
            AckCheck.Visibility = Visibility.Visible;
            if (!string.IsNullOrWhiteSpace(ackLabel)) AckCheck.Content = ackLabel;
            ConfirmBtn.IsEnabled = false;
            AckCheck.Checked += (_, _) => ConfirmBtn.IsEnabled = true;
            AckCheck.Unchecked += (_, _) => ConfirmBtn.IsEnabled = false;
        }
    }

    public static bool Confirm(
        string title,
        string message,
        string? impactDetails = null,
        string? warningBanner = null,
        bool isDestructive = false,
        bool requireExplicitAck = false,
        string? ackLabel = null)
    {
        var dlg = new ConfirmationDialog(title, message, impactDetails, warningBanner, isDestructive, requireExplicitAck, ackLabel);
        return dlg.ShowDialog() == true;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
