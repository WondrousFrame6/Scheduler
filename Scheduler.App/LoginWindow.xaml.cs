using System.IO;
using System.Windows;
using Scheduler.Core;
using Scheduler.Data;

namespace Scheduler.App;

public partial class LoginWindow : Window
{
    private static string DbPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "schedule.db");

    public LoginWindow() => InitializeComponent();

    private void OnLogin(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(DbPath))
        {
            ErrorBox.Text = $"Файл базы данных «{DbPath}» не найден. " +
                            "Запустите генератор: dotnet run --project Scheduler.Tests -- seed";
            return;
        }

        using var db = new ScheduleContext(DbPath);
        db.Database.EnsureCreated();

        var user = db.Users.FirstOrDefault(u => u.Login == LoginBox.Text.Trim());

        if (user is null)
        {
            ErrorBox.Text = $"Пользователь '{LoginBox.Text}' не найден в БД";
            return;
        }

        bool passwordValid = PasswordHasher.Verify(PasswordBox.Password, user.PasswordHash);

        if (!passwordValid)
        {
            ErrorBox.Text = "Неверный пароль";
            return;
        }

        var main = new MainWindow(user);
        main.Show();
        Close();
    }
}