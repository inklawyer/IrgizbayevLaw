using System.IO;
using System.Windows;
using IrgizbayevLaw.Infrastructure.Database;

namespace IrgizbayevLaw.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var dataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IRGIZBAYEV LAW");
        var databasePath = Path.Combine(dataRoot, "Database", "practice.db");

        try
        {
            await DatabaseInitializer.InitializeAsync(databasePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось подготовить рабочую базу данных.\n\n{ex}",
                "IRGIZBAYEV LAW — ошибка базы данных",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
            return;
        }

        try
        {
            var mainWindow = new MainWindow(databasePath);
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось открыть окно приложения.\n\n{ex}",
                "IRGIZBAYEV LAW — ошибка интерфейса",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }
}
