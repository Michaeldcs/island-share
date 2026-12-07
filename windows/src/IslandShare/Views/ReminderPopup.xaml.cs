using System.Windows;
using IslandShare.Services;

namespace IslandShare.Views;

public partial class ReminderPopup : Window
{
    public ReminderPopup(ReminderService.Reminder reminder)
    {
        InitializeComponent();
        ReminderTextBlock.Text = reminder.Text;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
