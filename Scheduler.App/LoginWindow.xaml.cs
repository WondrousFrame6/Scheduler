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
        ErrorBox.Text = "";
        InfoBox.Text = "";

        try
        {
            if (!File.Exists(DbPath))
            {
                using var seedDb = new ScheduleContext(DbPath);
                DbSeeder.Seed(seedDb, new DateTime(2026, 12, 7));
                InfoBox.Text = "Создана демонстрационная база данных (4 врача, 300 заявок).";
            }

            using var db = new ScheduleContext(DbPath);
            db.Database.EnsureCreated();

            var user = db.Users.FirstOrDefault(u => u.Login == LoginBox.Text.Trim());
            if (user is null)
            {
                ErrorBox.Text = $"Пользователь '{LoginBox.Text}' не найден.";
                return;
            }

            if (!PasswordHasher.Verify(PasswordBox.Password, user.PasswordHash))
            {
                ErrorBox.Text = "Неверный пароль.";
                return;
            }

            var main = new MainWindow(user);
            main.Show();
            Close();
        }
        catch (Exception ex)
        {
            ErrorBox.Text = $"Ошибка входа: {ex.Message}";
        }
    }
}
