using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using IrgizbayevLaw.Infrastructure.Database;
using IrgizbayevLaw.Services.Backup;

namespace IrgizbayevLaw.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length == 3 && string.Equals(e.Args[0], "--restore-after-exit", StringComparison.Ordinal))
        {
            await RestoreAfterExitAsync(e.Args[1], int.Parse(e.Args[2], CultureInfo.InvariantCulture));
            Shutdown();
            return;
        }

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
    private static async Task RestoreAfterExitAsync(string archivePath, int parentProcessId)
    {
        try
        {
            try
            {
                using var parent = Process.GetProcessById(parentProcessId);
                await parent.WaitForExitAsync();
            }
            catch (ArgumentException)
            {
                // The main application has already exited.
            }

            var dataRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "IRGIZBAYEV LAW");
            var databasePath = Path.Combine(dataRoot, "Database", "practice.db");
            var documentsPath = Path.Combine(dataRoot, "Documents");
            var service = new BackupService(databasePath, documentsPath);
            await service.RestoreAsync(archivePath);

            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("Не удалось определить файл запуска программы.");
            Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось восстановить данные из резервной копии. Исходные данные могли остаться без изменений.\n\n{ex}",
                "IRGIZBAYEV LAW — ошибка восстановления",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
