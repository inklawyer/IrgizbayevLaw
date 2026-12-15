using System.IO;
using System.Windows;
using IrgizbayevLaw.Infrastructure.Database;

namespace IrgizbayevLaw.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var dataRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "IRGIZBAYEV LAW");
            var databasePath = Path.Combine(dataRoot, "Database", "practice.db");
            await DatabaseInitializer.InitializeAsync(databasePath);

            var mainWindow = new MainWindow(databasePath);
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось подготовить рабочую базу данных.\n\n{ex.Message}",
                "IRGIZBAYEV LAW — ошибка запуска",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }
}
