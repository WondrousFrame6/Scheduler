using System.Windows;
using Microsoft.Win32;
using Scheduler.Core;

namespace Scheduler.App;

public partial class MainWindow : Window
{
    private readonly ScheduleViewModel _vm;

    public MainWindow(User user)
    {
        InitializeComponent();
        _vm = new ScheduleViewModel(user);
        _vm.LogoutRequested += OnLogout;
        DataContext = _vm;
    }

    private void OnLogout(object? sender, EventArgs e)
    {
        var login = new LoginWindow();
        login.Show();
        Close();
    }

    private void OnImportDoctors(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "CSV|*.csv" };
        if (dlg.ShowDialog() == true) _vm.ImportDoctors(dlg.FileName);
    }

    private void OnImportRequests(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "CSV|*.csv" };
        if (dlg.ShowDialog() == true) _vm.ImportRequests(dlg.FileName);
    }
}