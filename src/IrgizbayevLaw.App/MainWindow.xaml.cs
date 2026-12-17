using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;
using Microsoft.Win32;
using System.Globalization;
using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using IrgizbayevLaw.Services.Clients;
using IrgizbayevLaw.Services.Cases;
using IrgizbayevLaw.Services.Assignments;
using IrgizbayevLaw.Services.Deadlines;
using IrgizbayevLaw.Services.Documents;
using IrgizbayevLaw.Services.Finance;
using IrgizbayevLaw.Services.Contracts;
using IrgizbayevLaw.Services.Backup;
using Microsoft.EntityFrameworkCore;

namespace IrgizbayevLaw.App;

public partial class MainWindow : Window
{
    private readonly string _databasePath;
    private readonly DbContextOptions<PracticeDbContext> _dbOptions;
    private readonly HashSet<string> _shownReminderKeys = new(StringComparer.Ordinal);
    private readonly System.Windows.Threading.DispatcherTimer _reminderTimer = new() { Interval = TimeSpan.FromMinutes(15) };
    private bool _isLoadingYearOptions;
    private int? SelectedYear => YearFilterBox.SelectedItem is string value && int.TryParse(value, out var year) ? year : null;

    public MainWindow(string databasePath)
    {
        InitializeComponent();
        _databasePath = databasePath;
        _reminderTimer.Tick += async (_, _) => await CheckDeadlineRemindersAsync();
        Closed += (_, _) => _reminderTimer.Stop();
        _dbOptions = new DbContextOptionsBuilder<PracticeDbContext>()
            .UseSqlite($"Data Source={_databasePath};Foreign Keys=True;Pooling=True")
            .Options;
        Loaded += async (_, _) =>
        {
            await InitializeYearFilterAsync();
            await RefreshDashboardAsync();
            await CheckDeadlineRemindersAsync();
            _reminderTimer.Start();
        };
    }

    private PracticeDbContext CreateDb() => new(_dbOptions);

    private async Task InitializeYearFilterAsync()
    {
        _isLoadingYearOptions = true;
        try
        {
            var years = new HashSet<int> { DateTime.Today.Year };
            await using (var db = CreateDb())
            {
                years.UnionWith(await db.Cases.AsNoTracking().Select(x => x.Year).Distinct().ToListAsync());
                years.UnionWith(await db.Assignments.AsNoTracking().Select(x => x.Year).Distinct().ToListAsync());
            }
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_databasePath};Foreign Keys=True"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT DISTINCT CAST(substr(CreatedAt,1,4) AS INTEGER) FROM Documents WHERE IsVoided=0;";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    if (!reader.IsDBNull(0)) years.Add(reader.GetInt32(0));
            }
            YearFilterBox.ItemsSource = new[] { "Все годы" }.Concat(years.OrderByDescending(x => x).Select(x => x.ToString(CultureInfo.InvariantCulture))).ToList();
            YearFilterBox.SelectedItem = DateTime.Today.Year.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex) { ShowError("Не удалось загрузить список годов", ex); }
        finally { _isLoadingYearOptions = false; }
    }

    private async void YearFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingYearOptions || !IsLoaded) return;
        if (HomePage.Visibility == Visibility.Visible) await RefreshDashboardAsync();
        else if (CasesPage.Visibility == Visibility.Visible) await LoadCasesAsync(GlobalSearchBox.Text);
        else if (AssignmentsPage.Visibility == Visibility.Visible) await LoadAssignmentsAsync(GlobalSearchBox.Text);
        else if (DocumentsPage.Visibility == Visibility.Visible) await LoadDocumentsAsync(GlobalSearchBox.Text);
    }

    

    private async Task RefreshDashboardAsync()
    {
        try
        {
            await using var db = CreateDb();
            var clients = await db.Clients.CountAsync(x => !x.IsArchived);
            var selectedYear = SelectedYear;
            var cases = selectedYear.HasValue
                ? await db.Cases.CountAsync(x => !x.IsVoided && x.Year == selectedYear.Value)
                : await db.Cases.CountAsync(x => !x.IsVoided);
            var deadlines = await db.Deadlines.CountAsync(x => x.Status != "Completed" && x.Status != "Cancelled");
            var assignments = selectedYear.HasValue
                ? await db.Assignments.CountAsync(x => !x.IsVoided && x.Year == selectedYear.Value)
                : await db.Assignments.CountAsync(x => !x.IsVoided);
            ClientCountText.Text = clients.ToString();
            CaseCountText.Text = cases.ToString();
            DeadlineCountText.Text = deadlines.ToString();
            AssignmentCountText.Text = assignments.ToString();
            var today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
            var soon = DateOnly.FromDateTime(DateTime.Today.AddDays(7)).ToString("yyyy-MM-dd");
            var urgent = await db.Deadlines.AsNoTracking().Where(x => (x.Status == "Pending" || x.Status == "InProgress" || x.Status == "Overdue") && string.Compare(x.DueDate, soon) <= 0).OrderBy(x => x.DueDate).Take(8).ToListAsync();
            var overdueCount = urgent.Count(x => string.Compare(x.DueDate, today) < 0);
            HomeDeadlinesText.Text = urgent.Count == 0 ? "Ближайших открытых сроков нет." :
                (overdueCount > 0 ? $"Просрочено: {overdueCount}. " : "") + "Ближайшие сроки: " + string.Join("; ", urgent.Select(x => $"{x.DueDate} — {x.Title}"));
        }
        catch (Exception ex) { ShowError("Не удалось загрузить показатели", ex); }
    }

    private async Task CheckDeadlineRemindersAsync()
    {
        try
        {
            await using var db = CreateDb();
            var service = new DeadlineService(db);
            await service.GetOverdueAsync();
            var deadlines = await service.GetOpenAsync();
            var today = DateOnly.FromDateTime(DateTime.Today);
            var reminders = DeadlineReminderPlanner.GetDueReminders(deadlines, today)
                .Where(x => !_shownReminderKeys.Contains($"{x.DeadlineId}:{x.DueDate:yyyy-MM-dd}"))
                .ToList();
            if (reminders.Count == 0) return;

            foreach (var reminder in reminders)
                _shownReminderKeys.Add($"{reminder.DeadlineId}:{reminder.DueDate:yyyy-MM-dd}");

            var lines = reminders.Take(12).Select(x =>
            {
                var timing = x.DaysRemaining < 0
                    ? $"просрочен на {-x.DaysRemaining} дн."
                    : x.DaysRemaining == 0 ? "срок сегодня" : $"осталось {x.DaysRemaining} дн.";
                return $"• {x.Title} — {timing} ({x.DueDate:dd.MM.yyyy})";
            }).ToList();
            if (reminders.Count > 12) lines.Add($"И еще сроков: {reminders.Count - 12}.");
            MessageBox.Show(this, "Напоминания по срокам:\n\n" + string.Join("\n", lines),
                "IRGIZBAYEV LAW — сроки", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось проверить напоминания по срокам", ex); }
    }

    private async Task LoadClientsAsync(string query = "")
    {
        try
        {
            await using var db = CreateDb();
            var service = new ClientService(db);
            List<Client> clients;
            if (string.IsNullOrWhiteSpace(query))
                clients = await db.Clients.AsNoTracking().Include(x => x.Contacts).Where(x => !x.IsArchived).OrderBy(x => x.FullName).Take(500).ToListAsync();
            else
                clients = (await service.SearchAsync(query)).Where(x => !x.IsArchived).ToList();
            ClientsGrid.ItemsSource = clients.Select(x => new ClientRow(x.ClientId, x.FullName, x.Iin ?? "", x.BirthDate ?? "",
                string.Join("; ", x.Contacts.Select(c => c.ContactValue)), x.Address ?? "")).ToList();
            ClientResultText.Text = $"Найдено: {clients.Count}";
        }
        catch (Exception ex) { ShowError("Не удалось загрузить клиентов", ex); }
    }

    private void ClientsGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ClientsGrid.SelectedItem is not ClientRow item) return;
        MessageBox.Show(
            $"ФИО: {item.FullName}\nИИН: {(string.IsNullOrWhiteSpace(item.Iin) ? "не указан" : item.Iin)}\nДата рождения: {(string.IsNullOrWhiteSpace(item.BirthDate) ? "не указана" : item.BirthDate)}\nТелефон / контакт: {(string.IsNullOrWhiteSpace(item.Contacts) ? "не указан" : item.Contacts)}\nАдрес: {(string.IsNullOrWhiteSpace(item.Address) ? "не указан" : item.Address)}",
            "Карточка клиента", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void EditClient_Click(object sender, RoutedEventArgs e)
    {
        if (ClientsGrid.SelectedItem is not ClientRow row) { MessageBox.Show("Сначала выберите клиента в списке."); return; }
        try
        {
            await using var db = CreateDb();
            var service = new ClientService(db);
            var client = await service.GetAsync(row.ClientId);
            var dialog = new ClientEntryWindow(client) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var contacts = client.Contacts.Select(c => new ClientContactDraft(c.ContactType, c.ContactValue, c.IsPrimary)).ToArray();
            await service.UpdateAsync(client.ClientId, new ClientDraft(dialog.FullName, dialog.Iin, dialog.BirthDate, dialog.Address, client.Notes, contacts));
            await LogActionAsync("Изменен", "Клиент", client.ClientId, dialog.FullName);
            await LoadClientsAsync(); await RefreshDashboardAsync();
            MessageBox.Show("Изменения сохранены.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось изменить клиента", ex); }
    }

    private async Task LoadDeadlinesAsync(string query = "")
    {
        try
        {
            await using var db = CreateDb();
            var service = new DeadlineService(db);
            await service.GetOverdueAsync();
            var items = await service.GetOpenAsync();
            var clientIds = items.SelectMany(x => x.Links).Where(x => x.ClientId.HasValue).Select(x => x.ClientId!.Value).Distinct().ToArray();
            var caseIds = items.SelectMany(x => x.Links).Where(x => x.CaseId.HasValue).Select(x => x.CaseId!.Value).Distinct().ToArray();
            var assignmentIds = items.SelectMany(x => x.Links).Where(x => x.AssignmentId.HasValue).Select(x => x.AssignmentId!.Value).Distinct().ToArray();
            var clients = await db.Clients.Where(x => clientIds.Contains(x.ClientId)).ToDictionaryAsync(x => x.ClientId, x => x.FullName);
            var cases = await db.Cases.Where(x => caseIds.Contains(x.CaseId)).ToDictionaryAsync(x => x.CaseId, x => x.CaseNumber);
            var assignments = await db.Assignments.Where(x => assignmentIds.Contains(x.AssignmentId)).ToDictionaryAsync(x => x.AssignmentId, x => x.AssignmentNumber);
            var rows = items.Select(x => new DeadlineRow(x.DeadlineId, x.Title, x.DueDate, StatusName(x.Status),
                LinkName(x.Links.FirstOrDefault(), clients, cases, assignments), x.Description ?? "")).ToList();
            var term = query?.Trim();
            if (!string.IsNullOrEmpty(term)) rows = rows.Where(x => x.Title.Contains(term, StringComparison.OrdinalIgnoreCase) || x.LinkText.Contains(term, StringComparison.OrdinalIgnoreCase) || x.DueDate.Contains(term, StringComparison.OrdinalIgnoreCase) || x.Description.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            DeadlinesGrid.ItemsSource = rows;
            DeadlineResultText.Text = $"Открытых сроков: {rows.Count}";
        }
        catch (Exception ex) { ShowError("Не удалось загрузить сроки", ex); }
    }

    private async void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        var section = button.Tag?.ToString() ?? "Home";
        YearFilterPanel.Visibility = section is "Home" or "Cases" or "Assignments" or "Documents" or "Archive" ? Visibility.Visible : Visibility.Collapsed;
        HomePage.Visibility = section == "Home" ? Visibility.Visible : Visibility.Collapsed;
        ClientsPage.Visibility = section == "Clients" ? Visibility.Visible : Visibility.Collapsed;
        DeadlinesPage.Visibility = section == "Deadlines" ? Visibility.Visible : Visibility.Collapsed;
        CasesPage.Visibility = section == "Cases" ? Visibility.Visible : Visibility.Collapsed;
        AssignmentsPage.Visibility = section == "Assignments" ? Visibility.Visible : Visibility.Collapsed;
        DocumentsPage.Visibility = section is "Documents" or "Archive" ? Visibility.Visible : Visibility.Collapsed;
        FinancePage.Visibility = section == "Finance" ? Visibility.Visible : Visibility.Collapsed;
        ContractsPage.Visibility = section == "Contracts" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = section == "Settings" ? Visibility.Visible : Visibility.Collapsed;
        AuditPage.Visibility = section == "Audit" ? Visibility.Visible : Visibility.Collapsed;
        ReportsPage.Visibility = section == "Reports" ? Visibility.Visible : Visibility.Collapsed;
        ComingSoonPage.Visibility = section is "Home" or "Clients" or "Deadlines" or "Cases" or "Assignments" or "Documents" or "Archive" or "Finance" or "Contracts" or "Settings" or "Reports" or "Audit" ? Visibility.Collapsed : Visibility.Visible;
        PageTitle.Text = button.Content?.ToString() ?? "Раздел";
        ComingSoonTitle.Text = PageTitle.Text;
        GlobalSearchBox.Text = "";
        if (section == "Clients") await LoadClientsAsync();
        else if (section == "Deadlines") await LoadDeadlinesAsync();
        else if (section == "Cases") await LoadCasesAsync();
        else if (section == "Assignments") await LoadAssignmentsAsync();
        else if (section is "Documents" or "Archive") await LoadDocumentsAsync();
        else if (section == "Finance") await LoadFinanceAsync();
        else if (section == "Contracts") await LoadContractsAsync();
        else if (section == "Reports") await LoadReportsAsync();
        else if (section == "Audit") await LoadAuditAsync();
        else if (section == "Settings") await LoadSettingsAsync();
        else if (section == "Home") await RefreshDashboardAsync();
    }

    private async void GlobalSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (ClientsPage.Visibility == Visibility.Visible) await LoadClientsAsync(GlobalSearchBox.Text);
        else if (CasesPage.Visibility == Visibility.Visible) await LoadCasesAsync(GlobalSearchBox.Text);
        else if (AssignmentsPage.Visibility == Visibility.Visible) await LoadAssignmentsAsync(GlobalSearchBox.Text);
        else if (DocumentsPage.Visibility == Visibility.Visible) await LoadDocumentsAsync(GlobalSearchBox.Text);
        else if (DeadlinesPage.Visibility == Visibility.Visible) await LoadDeadlinesAsync(GlobalSearchBox.Text);
        else if (FinancePage.Visibility == Visibility.Visible) await LoadFinanceAsync(GlobalSearchBox.Text);
        else if (ContractsPage.Visibility == Visibility.Visible) await LoadContractsAsync(GlobalSearchBox.Text);
    }

    private async void GlobalSearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter || string.IsNullOrWhiteSpace(GlobalSearchBox.Text)) return;
        e.Handled = true;
        await ShowGlobalSearchAsync(GlobalSearchBox.Text);
    }

    private async Task ShowGlobalSearchAsync(string query)
    {
        try
        {
            var term = query.Trim();
            await using var db = CreateDb();
            var rows = new List<GlobalSearchRow>();
            var clients = await new ClientService(db).SearchAsync(term, 200);
            rows.AddRange(clients.Where(x => !x.IsArchived).Select(x =>
                new GlobalSearchRow("Клиент", x.Iin ?? "", x.FullName, x.Address ?? "")));
            var cases = await new CaseService(db).SearchAsync(term, year: null);
            rows.AddRange(cases.Select(x =>
                new GlobalSearchRow("Судебное дело", x.CaseNumber, x.Client?.FullName ?? "", x.Title)));
            var assignments = await new AssignmentService(db).SearchAsync(term, year: null);
            rows.AddRange(assignments.Select(x =>
                new GlobalSearchRow("Отдельное поручение", x.AssignmentNumber, x.Client?.FullName ?? "", x.Title)));
            var documents = await CreateDocumentService().SearchAsync(term, year: null);
            rows.AddRange(documents.Select(x =>
                new GlobalSearchRow("Документ", x.LinkedTo, "", x.OriginalFileName)));

            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                ItemsSource = rows,
                Margin = new Thickness(14)
            };
            grid.Columns.Add(new DataGridTextColumn { Header = "Раздел", Binding = new System.Windows.Data.Binding(nameof(GlobalSearchRow.Section)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = "Номер / связь", Binding = new System.Windows.Data.Binding(nameof(GlobalSearchRow.Reference)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = "Клиент", Binding = new System.Windows.Data.Binding(nameof(GlobalSearchRow.ClientName)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = "Наименование / файл", Binding = new System.Windows.Data.Binding(nameof(GlobalSearchRow.Description)), Width = new DataGridLength(3, DataGridLengthUnitType.Star) });
            var content = new DockPanel();
            var summary = new TextBlock
            {
                Text = $"Найдено записей: {rows.Count}",
                Margin = new Thickness(14, 14, 14, 0),
                Foreground = System.Windows.Media.Brushes.DimGray
            };
            DockPanel.SetDock(summary, Dock.Top);
            content.Children.Add(summary);
            content.Children.Add(grid);
            var window = new Window
            {
                Owner = this,
                Title = "Поиск по всей программе",
                Width = 980,
                Height = 600,
                MinWidth = 760,
                MinHeight = 420,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = content
            };
            window.ShowDialog();
        }
        catch (Exception ex) { ShowError("Не удалось выполнить общий поиск", ex); }
    }

    private sealed record GlobalSearchRow(string Section, string Reference, string ClientName, string Description);

    private async Task LoadAuditAsync()
    {
        try
        {
            await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_databasePath};Foreign Keys=True");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT EventDate, ActionType, ObjectType, COALESCE(Description,'') FROM ActivityLog ORDER BY ActivityId DESC LIMIT 1000;";
            var rows = new List<AuditRow>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                rows.Add(new AuditRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
            AuditGrid.ItemsSource = rows;
        }
        catch (Exception ex) { ShowError("Не удалось загрузить журнал действий", ex); }
    }

    private async Task LogActionAsync(string actionType, string objectType, long? objectId, string description)
    {
        try
        {
            await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_databasePath};Foreign Keys=True");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO ActivityLog(EventDate, UserId, ActionType, ObjectType, ObjectId, Description) VALUES($date,NULL,$action,$type,$id,$description);";
            command.Parameters.AddWithValue("$date", DateTimeOffset.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$action", actionType);
            command.Parameters.AddWithValue("$type", objectType);
            command.Parameters.AddWithValue("$id", (object?)objectId ?? DBNull.Value);
            command.Parameters.AddWithValue("$description", description);
            await command.ExecuteNonQueryAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Данные сохранены, но запись в журнал действий не удалась.\n\n{ex.Message}",
                "Предупреждение журнала", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task LoadReportsAsync()
    {
        try
        {
            await using var db = CreateDb();
            var clients = await db.Clients.CountAsync(x => !x.IsArchived);
            var cases = await db.Cases.CountAsync(x => !x.IsVoided);
            var assignments = await db.Assignments.CountAsync(x => !x.IsVoided);
            var deadlines = await db.Deadlines.CountAsync(x => x.Status != "Completed" && x.Status != "Cancelled");
            await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_databasePath};Foreign Keys=True");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Documents WHERE IsVoided=0;";
            var documents = Convert.ToInt64(await command.ExecuteScalarAsync());
            ReportSummaryText.Text = $"Клиенты: {clients}   |   Дела: {cases}   |   Поручения: {assignments}   |   Открытые сроки: {deadlines}   |   Документы в архиве: {documents}";
        }
        catch (Exception ex) { ShowError("Не удалось подготовить сводку", ex); }
    }

    private async void ExportReport_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.SaveFileDialog { Title = "Сохранить отчет", Filter = "Таблица CSV для Excel|*.csv", FileName = $"IRGIZBAYEV_LAW_report_{DateTime.Now:yyyyMMdd}.csv", AddExtension = true, DefaultExt = ".csv" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            await using var db = CreateDb();
            var lines = new List<string> { "Раздел;Дата;Номер;Клиент;Название;Статус и расчет;Сумма, ₸" };
            static string Cell(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
            static string Money(long tiyn) => (tiyn / 100m).ToString("N2", CultureInfo.CurrentCulture);

            var clients = await db.Clients.AsNoTracking().Where(x => !x.IsArchived).OrderBy(x => x.FullName).ToListAsync();
            var clientsById = clients.ToDictionary(x => x.ClientId);
            foreach (var x in clients) lines.Add(string.Join(";", "Клиенты", "", "", Cell(x.FullName), "", "Активен", ""));

            var cases = await db.Cases.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderBy(x => x.CaseNumber).ToListAsync();
            var casesById = cases.ToDictionary(x => x.CaseId);
            foreach (var x in cases) lines.Add(string.Join(";", "Судебные дела", x.Year, Cell(x.CaseNumber), Cell(x.Client?.FullName), Cell(x.Title), Cell(x.CourtName), Money(x.ServicePrice)));

            var assignments = await db.Assignments.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderBy(x => x.AssignmentNumber).ToListAsync();
            var assignmentsById = assignments.ToDictionary(x => x.AssignmentId);
            foreach (var x in assignments) lines.Add(string.Join(";", "Отдельные поручения", x.Year, Cell(x.AssignmentNumber), Cell(x.Client?.FullName), Cell(x.Title), Cell(ContractStatusName(x.ContractStatus)), Money(x.ServicePrice)));

            var deadlines = await db.Deadlines.AsNoTracking().OrderBy(x => x.DueDate).ToListAsync();
            foreach (var x in deadlines) lines.Add(string.Join(";", "Сроки", Cell(x.DueDate), "", "", Cell(x.Title), Cell(StatusName(x.Status)), ""));

            var documents = await CreateDocumentService().SearchAsync(take: 5000);
            foreach (var x in documents)
                lines.Add(string.Join(";", "Документы", Cell(x.CreatedAt), "", Cell(x.LinkedTo), Cell(x.OriginalFileName), Cell($"{x.FileSize:N0} байт; SHA-256 {x.Sha256}"), ""));

            var payments = await db.Payments.AsNoTracking().OrderBy(x => x.PaymentDate).ThenBy(x => x.PaymentId).ToListAsync();
            var paymentsById = payments.ToDictionary(x => x.PaymentId);
            foreach (var x in payments)
            {
                var clientName = clientsById.TryGetValue(x.ClientId, out var client) ? client.FullName : "";
                var reversed = await db.PaymentReversals.AsNoTracking().AnyAsync(r => r.PaymentId == x.PaymentId);
                lines.Add(string.Join(";", "Поступления", Cell(x.PaymentDate), Cell(x.ReferenceNumber), Cell(clientName), "", Cell(reversed ? "Сторнировано; исходная запись сохранена" : x.ReceivedBy == "User" ? "Пользователю" : "Партнеру"), Money(x.Amount)));
            }

            var allocations = await db.PaymentAllocations.AsNoTracking().Include(x => x.Distribution).OrderBy(x => x.AllocationId).ToListAsync();
            var allocationsByPayment = allocations.GroupBy(x => x.PaymentId).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var allocation in allocations.Where(x => x.Distribution is not null))
            {
                if (!paymentsById.TryGetValue(allocation.PaymentId, out var payment)) continue;
                var distribution = allocation.Distribution!;
                var matter = allocation.CaseId is long caseId && casesById.TryGetValue(caseId, out var legalCase)
                    ? legalCase.CaseNumber
                    : allocation.AssignmentId is long assignmentId && assignmentsById.TryGetValue(assignmentId, out var assignment)
                        ? assignment.AssignmentNumber : "Связь не найдена";
                var clientName = clientsById.TryGetValue(payment.ClientId, out var client) ? client.FullName : "";
                var calculation = $"Налог пользователя: {Money(distribution.UserTaxAmount)}; доля пользователя: {Money(distribution.UserShare)}; доля партнера: {Money(distribution.PartnerShare)}";
                lines.Add(string.Join(";", "Распределение поступления", Cell(payment.PaymentDate), Cell(matter), Cell(clientName), Cell(distribution.ContractPartySnapshot), Cell(calculation), Money(distribution.GrossAmount)));
            }

            var paymentReversals = await db.PaymentReversals.AsNoTracking().OrderBy(x => x.ReversalDate).ToListAsync();
            foreach (var reversal in paymentReversals)
            {
                if (!paymentsById.TryGetValue(reversal.PaymentId, out var payment)) continue;
                var clientName = clientsById.TryGetValue(payment.ClientId, out var client) ? client.FullName : "";
                lines.Add(string.Join(";", "Сторно поступления", Cell(reversal.ReversalDate), Cell(payment.ReferenceNumber), Cell(clientName), "", Cell(reversal.Reason), "-" + Money(payment.Amount)));
                if (!allocationsByPayment.TryGetValue(payment.PaymentId, out var paymentAllocations)) continue;
                foreach (var allocation in paymentAllocations.Where(x => x.Distribution is not null))
                {
                    var distribution = allocation.Distribution!;
                    var matter = allocation.CaseId is long caseId && casesById.TryGetValue(caseId, out var legalCase)
                        ? legalCase.CaseNumber
                        : allocation.AssignmentId is long assignmentId && assignmentsById.TryGetValue(assignmentId, out var assignment)
                            ? assignment.AssignmentNumber : "Связь не найдена";
                    var calculation = $"Налог пользователя: -{Money(distribution.UserTaxAmount)}; доля пользователя: -{Money(distribution.UserShare)}; доля партнера: -{Money(distribution.PartnerShare)}";
                    lines.Add(string.Join(";", "Сторно распределения", Cell(reversal.ReversalDate), Cell(matter), Cell(clientName), "", Cell(calculation), "-" + Money(distribution.GrossAmount)));
                }
            }

            var transfers = await db.Transfers.AsNoTracking().OrderBy(x => x.TransferDate).ThenBy(x => x.TransferId).ToListAsync();
            var transferReversals = await db.TransferReversals.AsNoTracking().ToDictionaryAsync(x => x.TransferId);
            foreach (var x in transfers)
            {
                lines.Add(string.Join(";", "Фактическая передача", Cell(x.TransferDate), Cell(x.TransferId.ToString()), "", "",
                    Cell($"{x.FromParty} → {x.ToParty}" + (x.Notes is null ? "" : "; " + x.Notes)), Money(x.Amount)));
                if (transferReversals.TryGetValue(x.TransferId, out var reversal))
                    lines.Add(string.Join(";", "Сторно передачи", Cell(reversal.ReversalDate), Cell(x.TransferId.ToString()), "", "", Cell(reversal.Reason), "-" + Money(x.Amount)));
            }

            var obligations = await new FinanceService(db).GetOpenObligationsAsync();
            foreach (var x in obligations)
                lines.Add(string.Join(";", "Непогашенное обязательство", "", Cell(x.MatterLabel), Cell(x.ClientName), "",
                    Cell(x.FromParty == "User" ? "Пользователь должен партнеру" : "Партнер должен пользователю"), Money(x.Outstanding)));

            await File.WriteAllLinesAsync(picker.FileName, lines, new System.Text.UTF8Encoding(true));
            MessageBox.Show($"Отчет сохранен: {picker.FileName}", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось сохранить отчет", ex); }
    }

    private async Task<int[]> GetReminderDaysAsync()
    {
        try
        {
            await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_databasePath};Foreign Keys=True");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT SettingValue FROM Settings WHERE SettingKey='DeadlineReminderDays';";
            var value = (string?)await command.ExecuteScalarAsync();
            var parsed = (value ?? "7,3,1,0").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out var day) ? day : -1).Where(x => x is >= 0 and <= 365).Distinct().OrderDescending().ToArray();
            return parsed.Length == 0 ? [7, 3, 1, 0] : parsed;
        }
        catch { return [7, 3, 1, 0]; }
    }

    private async void LoadSettings_Click(object sender, RoutedEventArgs e) => await LoadSettingsAsync();

    private async Task LoadSettingsAsync()
    {
        var days = await GetReminderDaysAsync();
        ReminderDaysBox.Text = string.Join(", ", days);
    }

    private async void SaveReminderSettings_Click(object sender, RoutedEventArgs e)
    {
        var parsed = ReminderDaysBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var day) ? day : -1).ToArray();
        if (parsed.Length == 0 || parsed.Any(x => x is < 0 or > 365))
        {
            MessageBox.Show("Введите одно или несколько целых чисел от 0 до 365 через запятую. 0 означает напоминание в день срока.");
            return;
        }
        var value = string.Join(",", parsed.Distinct().OrderDescending());
        try
        {
            await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_databasePath};Foreign Keys=True");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO Settings(SettingKey,SettingValue,UpdatedAt) VALUES('DeadlineReminderDays',$value,$date) ON CONFLICT(SettingKey) DO UPDATE SET SettingValue=excluded.SettingValue,UpdatedAt=excluded.UpdatedAt;";
            command.Parameters.AddWithValue("$value", value);
            command.Parameters.AddWithValue("$date", DateTimeOffset.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync();
            ReminderDaysBox.Text = string.Join(", ", parsed.Distinct().OrderDescending());
            MessageBox.Show("Настройки напоминаний сохранены.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось сохранить настройки", ex); }
    }

    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.SaveFileDialog { Title = "Сохранить резервную копию", Filter = "Резервная копия IRGIZBAYEV LAW|*.zip", FileName = $"IRGIZBAYEV_LAW_backup_{DateTime.Now:yyyyMMdd_HHmm}.zip", AddExtension = true, DefaultExt = ".zip" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var service = new BackupService(_databasePath, Path.Combine(Path.GetDirectoryName(_databasePath)!, "Documents"));
            var result = await service.CreateAsync(picker.FileName);
            await LogActionAsync("Создана резервная копия", "Резервная копия", null, result.ArchivePath);
            MessageBox.Show($"Резервная копия создана.\n\nФайл: {result.ArchivePath}\nДокументов: {result.DocumentFileCount}\nОбщий размер файлов: {result.DocumentBytes:N0} байт",
                "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось создать резервную копию", ex); }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Выберите резервную копию IRGIZBAYEV LAW", Filter = "Резервная копия IRGIZBAYEV LAW|*.zip|Все файлы|*.*", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var service = new BackupService(_databasePath, Path.Combine(Path.GetDirectoryName(_databasePath)!, "Documents"));
            var preview = await service.InspectAsync(picker.FileName);
            var confirm = MessageBox.Show(
                $"Восстановить данные из выбранной копии? Текущая база и архив документов будут заменены.\n\nДата копии: {preview.CreatedAt.LocalDateTime:g}\nДокументов: {preview.DocumentFileCount}\nРазмер документов: {preview.DocumentBytes:N0} байт\n\nПеред продолжением закройте открытые окна файлов и документов.",
                "Подтверждение восстановления", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("Не удалось определить файл запуска программы.");
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("--restore-after-exit");
            startInfo.ArgumentList.Add(picker.FileName);
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            _ = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Не удалось запустить восстановление.");

            MessageBox.Show(
                "Программа сейчас закроется. Восстановление выполнится после закрытия, затем программа откроется автоматически. Не запускайте её вручную во время восстановления.",
                "Восстановление резервной копии", MessageBoxButton.OK, MessageBoxImage.Information);
            Application.Current.Shutdown();
        }
        catch (Exception ex) { ShowError("Не удалось восстановить резервную копию", ex); }
    }

    private async Task LoadContractsAsync(string query = "")
    {
        try
        {
            await using var db = CreateDb();
            var items = await new ContractService(db).SearchAsync(query);
            ContractsGrid.ItemsSource = items.Select(x => new ContractRow(x.ContractNumber ?? "Без номера", x.ContractDate ?? "Не указана",
                x.Client?.FullName ?? "", x.SignedBy == "User" ? "Пользователь" : "Партнер",
                x.Amount.HasValue ? (x.Amount.Value / 100m).ToString("N2", CultureInfo.CurrentCulture) : "Не указана",
                x.Status == "Active" ? "Действует" : x.Status)).ToList();
            ContractResultText.Text = $"Договоров: {items.Count}";
        }
        catch (Exception ex) { ShowError("Не удалось загрузить договоры", ex); }
    }

    private async void AddContract_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContractEntryWindow(_databasePath) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            var created = await new ContractService(db).CreateAsync(new ContractDraft(dialog.ContractNumber, dialog.ContractDate,
                dialog.ClientId, dialog.SignedBy, dialog.AmountTiyn, dialog.Notes));
            await LogActionAsync("Создан", "Договор", created.ContractId, created.ContractNumber ?? "Без номера");
            await LoadContractsAsync();
            MessageBox.Show("Договор сохранен.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось сохранить договор", ex); }
    }

    private async Task LoadFinanceAsync(string query = "")
    {
        try
        {
            await using var db = CreateDb();
            var service = new FinanceService(db);
            var balance = await service.GetPartnerBalanceAsync();
            FinanceBalanceText.Text = $"Пользователь должен партнеру: {balance.UserOwesPartner / 100m:N2} ₸   |   Партнер должен пользователю: {balance.PartnerOwesUser / 100m:N2} ₸";
            var rows = await (from p in db.Payments.AsNoTracking()
                              join c in db.Clients.AsNoTracking() on p.ClientId equals c.ClientId
                              orderby p.PaymentDate descending, p.PaymentId descending
                              select new PaymentRow(p.PaymentId, p.PaymentDate, c.FullName, p.Amount,
                                  p.ReceivedBy, db.PaymentReversals.Any(r => r.PaymentId == p.PaymentId)))
                .ToListAsync();
            var term = query?.Trim();
            if (!string.IsNullOrEmpty(term)) rows = rows.Where(x => x.ClientName.Contains(term, StringComparison.OrdinalIgnoreCase) || x.PaymentDate.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            PaymentsGrid.ItemsSource = rows.Select(x => new PaymentRow(x.PaymentId, x.PaymentDate, x.ClientName,
                x.Amount, x.ReceivedBy, x.IsReversed)).ToList();
            PaymentResultText.Text = $"Поступлений: {rows.Count}";
            var transfers = await db.Transfers.AsNoTracking().OrderByDescending(x => x.TransferDate).ThenByDescending(x => x.TransferId)
                .Select(x => new TransferRow(x.TransferId, x.TransferDate, x.FromParty, x.ToParty, x.Amount,
                    db.TransferReversals.Any(r => r.TransferId == x.TransferId))).ToListAsync();
            TransfersGrid.ItemsSource = transfers;
            TransferResultText.Text = $"Передач: {transfers.Count}";
        }
        catch (Exception ex) { ShowError("Не удалось загрузить платежи и расчеты", ex); }
    }

    private async void AddFinancialTerms_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new FinancialTermsEntryWindow(_databasePath) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedMatter is null) return;
        try
        {
            await using var db = CreateDb();
            var term = await new FinanceService(db).AddTermsAsync(new FinancialTermsDraft(
                dialog.SelectedMatter.CaseId, dialog.SelectedMatter.AssignmentId, dialog.ValidFrom,
                dialog.ContractParty, dialog.TaxRateBps, dialog.UserShareBps));
            await LogActionAsync("Изменены условия", "Финансы", term.FinancialTermsId, term.ValidFrom);
            await LoadFinanceAsync();
            MessageBox.Show($"Финансовые условия сохранены с {term.ValidFrom}.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось сохранить финансовые условия", ex); }
    }

    private async void RecordTransfer_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new TransferEntryWindow(_databasePath) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedObligation is null) return;
        try
        {
            await using var db = CreateDb();
            var transfer = await new FinanceService(db).RecordTransferAsync(new TransferDraft(dialog.TransferDate,
                dialog.SelectedObligation.FromParty, dialog.SelectedObligation.ToParty, dialog.AmountTiyn, dialog.Notes,
                [new TransferAllocationDraft(dialog.SelectedObligation.DistributionId, dialog.AmountTiyn)]));
            await LogActionAsync("Фактическая передача", "Партнерские расчеты", transfer.TransferId,
                $"{(transfer.Amount / 100m):N2} ₸");
            await LoadFinanceAsync();
            MessageBox.Show("Фактическая передача зарегистрирована.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось зарегистрировать передачу", ex); }
    }

    private async void ReverseTransfer_Click(object sender, RoutedEventArgs e)
    {
        if (TransfersGrid.SelectedItem is not TransferRow item) { MessageBox.Show("Сначала выберите передачу."); return; }
        if (item.IsReversed) { MessageBox.Show("Эта передача уже отменена."); return; }
        var dialog = new PaymentReversalEntryWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            await new FinanceService(db).ReverseTransferAsync(item.TransferId, dialog.ReversalDate, dialog.Reason);
            await LogActionAsync("Сторно передачи", "Партнерские расчеты", item.TransferId, dialog.Reason);
            await LoadFinanceAsync();
            MessageBox.Show("Сторно передачи сохранено отдельно; первоначальная запись осталась в истории.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось выполнить сторно передачи", ex); }
    }

    private async void ReversePayment_Click(object sender, RoutedEventArgs e)
    {
        if (PaymentsGrid.SelectedItem is not PaymentRow item) { MessageBox.Show("Сначала выберите поступление."); return; }
        if (item.IsReversed) { MessageBox.Show("Это поступление уже отменено."); return; }
        var dialog = new PaymentReversalEntryWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            await new FinanceService(db).ReversePaymentAsync(item.PaymentId, dialog.ReversalDate, dialog.Reason);
            await LogActionAsync("Сторно", "Поступление", item.PaymentId, dialog.Reason);
            await LoadFinanceAsync();
            MessageBox.Show("Сторно записано отдельно; первоначальное поступление сохранено в истории.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось выполнить сторно поступления", ex); }
    }

    private async void PaymentDetails_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (PaymentsGrid.SelectedItem is not PaymentRow item) return;
        try
        {
            await using var db = CreateDb();
            var payment = await db.Payments.AsNoTracking().Include(x => x.Allocations).ThenInclude(x => x.Distribution)
                .SingleAsync(x => x.PaymentId == item.PaymentId);
            var allocations = string.Join("\n", payment.Allocations.Select(a =>
            {
                var d = a.Distribution;
                var matter = a.CaseId.HasValue ? "Дело ID " + a.CaseId : "Поручение ID " + a.AssignmentId;
                return $"{matter}: {a.Amount / 100m:N2} ₸; удержание {((d?.DeductionAmount ?? 0) / 100m):N2}; доля пользователя {((d?.UserShare ?? 0) / 100m):N2}; доля партнера {((d?.PartnerShare ?? 0) / 100m):N2}";
            }));
            MessageBox.Show($"Дата: {payment.PaymentDate}\nКлиент: {item.ClientName}\nСумма: {payment.Amount / 100m:N2} ₸\nПолучатель: {item.ReceiverText}\nСостояние: {item.StatusText}\n\nРаспределение:\n{allocations}",
                "Карточка поступления", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось открыть поступление", ex); }
    }

    private async void AddPayment_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PaymentEntryWindow(_databasePath) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            var created = await new FinanceService(db).RecordPaymentAsync(new PaymentDraft(dialog.ClientId, dialog.PaymentDate,
                dialog.AmountTiyn, dialog.ReceivedBy, null, dialog.ReferenceNumber, dialog.Notes, dialog.Allocations));
            await LogActionAsync("Зарегистрировано", "Поступление", created.PaymentId, (created.Amount / 100m).ToString("N2", CultureInfo.CurrentCulture) + " ₸");
            await LoadFinanceAsync(); await RefreshDashboardAsync();
            MessageBox.Show("Поступление сохранено. Расчет долей зафиксирован на дату поступления.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось зарегистрировать поступление. Проверьте, что для выбранного дела или поручения заданы финансовые условия.", ex); }
    }

    private async Task LoadDocumentsAsync(string query = "")
    {
        try
        {
            var service = CreateDocumentService();
            var items = await service.SearchAsync(query, year: SelectedYear);
            DocumentsGrid.ItemsSource = items.Select(x => new DocumentRow(x.DocumentId, x.OriginalFileName,
                x.LinkedTo, x.FileSize, x.Sha256, x.StorageRelativePath)).ToList();
            DocumentResultText.Text = $"Найдено: {items.Count}";
        }
        catch (Exception ex) { ShowError("Не удалось загрузить электронный архив", ex); }
    }

    private DocumentStorageService CreateDocumentService() =>
        new($"Data Source={_databasePath};Foreign Keys=True;Pooling=True",
            Path.Combine(Path.GetDirectoryName(_databasePath)!, "Documents"));

    private async void AddDocument_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new DocumentEntryWindow(_databasePath) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var stored = await CreateDocumentService().AddAsync(dialog.FilePath, dialog.ClientId, dialog.CaseId, dialog.AssignmentId);
            await LogActionAsync("Добавлен", "Документ", stored.DocumentId, stored.OriginalFileName);
            await LoadDocumentsAsync();
            MessageBox.Show($"Файл добавлен в электронный архив.\n\n{stored.OriginalFileName}\nРазмер: {stored.FileSize:N0} байт",
                "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось добавить документ", ex); }
    }

    private async void OpenDocument_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentsGrid.SelectedItem is not DocumentRow row) { MessageBox.Show("Сначала выберите документ в списке."); return; }
        try
        {
            var item = await CreateDocumentService().GetAsync(row.DocumentId);
            var path = CreateDocumentService().GetAbsolutePath(item.StorageRelativePath);
            if (!File.Exists(path)) { MessageBox.Show("Файл отсутствует в хранилище. Добавьте его заново из исходного места."); return; }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError("Не удалось открыть документ", ex); }
    }

    private async void RegisterDocument_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentsGrid.SelectedItem is not DocumentRow row) { MessageBox.Show("Сначала выберите документ в списке."); return; }
        var dialog = new DocumentRegistrationEntryWindow(_databasePath) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedMatter is null) return;
        try
        {
            var result = await CreateDocumentService().RegisterAsync(row.DocumentId, dialog.SelectedMatter.CaseId,
                dialog.SelectedMatter.AssignmentId, new DocumentRegistrationDraft(dialog.Direction,
                    DateOnly.FromDateTime(dialog.RegistrationDate), dialog.DocumentDate, null, dialog.SenderRecipient, null, dialog.Notes));
            await LogActionAsync("Зарегистрирован", "Документ", row.DocumentId, result.RegistrationNumber);
            MessageBox.Show($"Документ зарегистрирован под номером:\n{result.RegistrationNumber}",
                "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось зарегистрировать документ в деле", ex); }
    }

    private async void ViewDocumentRegistrations_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentsGrid.SelectedItem is not DocumentRow row) { MessageBox.Show("Сначала выберите документ в списке."); return; }
        try
        {
            var registrations = await CreateDocumentService().GetRegistrationsAsync(row.DocumentId);
            var text = registrations.Count == 0 ? "Документ еще не зарегистрирован в деле или поручении." :
                string.Join("\n", registrations.Select(x => $"{x.RegistrationNumber} — {x.Direction}"));
            MessageBox.Show(text, "Регистрации документа", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось загрузить регистрации", ex); }
    }

    private async void AddDocumentVersion_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentsGrid.SelectedItem is not DocumentRow row) { MessageBox.Show("Сначала выберите документ в списке."); return; }
        var picker = new OpenFileDialog { Title = "Выберите новый файл версии", Filter = "Документы и изображения|*.pdf;*.doc;*.docx;*.rtf;*.odt;*.xls;*.xlsx;*.jpg;*.jpeg;*.png;*.tif;*.tiff|Все файлы|*.*" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var version = await CreateDocumentService().AddVersionAsync(row.DocumentId, picker.FileName);
            await LogActionAsync("Добавлена версия", "Документ", row.DocumentId, version.OriginalFileName);
            await LoadDocumentsAsync();
            MessageBox.Show($"Новая версия сохранена: {version.OriginalFileName}", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось сохранить новую версию", ex); }
    }

    private async void AddClient_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ClientEntryWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            var created = await new ClientService(db).CreateAsync(new ClientDraft(dialog.FullName, dialog.Iin, dialog.BirthDate, dialog.Address));
            await LogActionAsync("Создан", "Клиент", created.ClientId, created.FullName);
            await LoadClientsAsync();
            await RefreshDashboardAsync();
        }
        catch (DuplicateClientException duplicate)
        {
            var match = duplicate.Matches.First();
            var result = MessageBox.Show($"Возможно, клиент уже существует:\n{match.FullName}\nИИН: {match.Iin ?? "не указан"}\n\nСоздать новую карточку как другого человека?",
                "Проверка совпадений", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes) return;
            try
            {
                await using var db = CreateDb();
                await new ClientService(db).CreateAsync(new ClientDraft(dialog.FullName, dialog.Iin, dialog.BirthDate, dialog.Address), true);
                await LoadClientsAsync(); await RefreshDashboardAsync();
            }
            catch (Exception ex) { ShowError("Не удалось создать клиента", ex); }
        }
        catch (Exception ex) { ShowError("Не удалось создать клиента", ex); }
    }

    private async Task LoadCasesAsync(string query = "")
    {
        try
        {
            await using var db = CreateDb();
            var items = await new CaseService(db).SearchAsync(query, year: SelectedYear);
            CasesGrid.ItemsSource = items.Select(x => new CaseRow(x.CaseId, x.CaseNumber, x.Client?.FullName ?? "", CategoryName(x.CategoryCode), x.Title, x.CourtName ?? "", x.Year, (x.ServicePrice / 100m).ToString("N2", CultureInfo.CurrentCulture), ContractStatusName(x.ContractStatus))).ToList();
            CaseResultText.Text = $"Найдено: {items.Count}";
        }
        catch (Exception ex) { ShowError("Не удалось загрузить судебные дела", ex); }
    }

    private async Task LoadAssignmentsAsync(string query = "")
    {
        try
        {
            await using var db = CreateDb();
            var items = await new AssignmentService(db).SearchAsync(query, year: SelectedYear);
            AssignmentsGrid.ItemsSource = items.Select(x => new AssignmentRow(x.AssignmentId, x.AssignmentNumber, x.Client?.FullName ?? "", x.Title, x.Year, (x.ServicePrice / 100m).ToString("N2", CultureInfo.CurrentCulture), ContractStatusName(x.ContractStatus))).ToList();
            AssignmentResultText.Text = $"Найдено: {items.Count}";
        }
        catch (Exception ex) { ShowError("Не удалось загрузить отдельные поручения", ex); }
    }

    private async void AddCase_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CaseEntryWindow(_databasePath) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            var created = await new CaseService(db).CreateAsync(new CaseDraft(dialog.ClientId, dialog.CategoryCode, dialog.TitleValue,
                dialog.YearValue, dialog.CourtName, dialog.ContractStatus, dialog.ServicePrice));
            await LogActionAsync("Создано", "Судебное дело", created.CaseId, created.CaseNumber + " " + created.Title);
            await LoadCasesAsync(); await RefreshDashboardAsync();
            MessageBox.Show($"Создано судебное дело {created.CaseNumber}.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось создать судебное дело", ex); }
    }

    private async void EditCase_Click(object sender, RoutedEventArgs e)
    {
        if (CasesGrid.SelectedItem is not CaseRow row) { MessageBox.Show("Сначала выберите дело в списке."); return; }
        try
        {
            await using var db = CreateDb();
            var item = await db.Cases.SingleAsync(x => x.CaseId == row.CaseId);
            var dialog = new CaseEntryWindow(_databasePath, item) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            await new CaseService(db).UpdateDetailsAsync(item.CaseId, dialog.TitleValue, dialog.CourtName, dialog.ContractStatus, dialog.ServicePrice);
            await LogActionAsync("Изменено", "Судебное дело", item.CaseId, item.CaseNumber + " " + dialog.TitleValue);
            await LoadCasesAsync();
            MessageBox.Show("Изменения сохранены.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось изменить судебное дело", ex); }
    }

    private async void AddAssignment_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AssignmentEntryWindow(_databasePath) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            var created = await new AssignmentService(db).CreateAsync(new AssignmentDraft(dialog.ClientId, dialog.TitleValue,
                dialog.YearValue, null, dialog.ContractStatus, dialog.ServicePrice));
            await LogActionAsync("Создано", "Отдельное поручение", created.AssignmentId, created.AssignmentNumber + " " + created.Title);
            await LoadAssignmentsAsync(); await RefreshDashboardAsync();
            MessageBox.Show($"Создано отдельное поручение {created.AssignmentNumber}.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось создать отдельное поручение", ex); }
    }

    private void CasesGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (CasesGrid.SelectedItem is not CaseRow item) return;
        MessageBox.Show(
            $"Номер дела: {item.CaseNumber}\nКлиент: {item.ClientName}\nНаправление: {item.CategoryName}\nНаименование: {item.Title}\nСуд: {(string.IsNullOrWhiteSpace(item.CourtName) ? "не указан" : item.CourtName)}\nГод регистрации: {item.Year}\nСтоимость услуг: {item.ServicePrice:N0} ₸\nДоговор: {item.ContractStatusText}",
            "Карточка судебного дела", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void AssignmentsGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (AssignmentsGrid.SelectedItem is not AssignmentRow item) return;
        MessageBox.Show(
            $"Номер поручения: {item.AssignmentNumber}\nКлиент: {item.ClientName}\nСодержание: {item.Title}\nГод регистрации: {item.Year}\nСтоимость услуги: {item.ServicePrice:N0} ₸\nДоговор: {item.ContractStatusText}",
            "Карточка отдельного поручения", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void EditAssignment_Click(object sender, RoutedEventArgs e)
    {
        if (AssignmentsGrid.SelectedItem is not AssignmentRow row) { MessageBox.Show("Сначала выберите поручение в списке."); return; }
        try
        {
            await using var db = CreateDb();
            var item = await db.Assignments.SingleAsync(x => x.AssignmentId == row.AssignmentId);
            var dialog = new AssignmentEntryWindow(_databasePath, item) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            await new AssignmentService(db).UpdateDetailsAsync(item.AssignmentId, dialog.TitleValue, dialog.ContractStatus, dialog.ServicePrice);
            await LogActionAsync("Изменено", "Отдельное поручение", item.AssignmentId, item.AssignmentNumber + " " + dialog.TitleValue);
            await LoadAssignmentsAsync();
            MessageBox.Show("Изменения сохранены.", "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось изменить поручение", ex); }
    }

    private async void RefreshCases_Click(object sender, RoutedEventArgs e) => await LoadCasesAsync();
    private async void RefreshAssignments_Click(object sender, RoutedEventArgs e) => await LoadAssignmentsAsync();

    private async void AddDeadline_Click(object sender, RoutedEventArgs e)
    {
        var reminderDays = await GetReminderDaysAsync();
        var dialog = new DeadlineEntryWindow(_databasePath, reminderDays) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            var createdId = await new DeadlineService(db).CreateAsync(new DeadlineCreateRequest(dialog.TitleValue, dialog.Description,
                null, DateOnly.FromDateTime(dialog.DueDate), dialog.Link, ReminderDaysBefore: reminderDays));
            await LogActionAsync("Создан", "Срок", createdId, dialog.TitleValue);
            await LoadDeadlinesAsync(); await RefreshDashboardAsync();
        }
        catch (Exception ex) { ShowError("Не удалось создать срок", ex); }
    }

    private async void CompleteDeadline_Click(object sender, RoutedEventArgs e)
    {
        if (DeadlinesGrid.SelectedItem is not DeadlineRow item)
        {
            MessageBox.Show("Сначала выберите срок в списке.", "Контроль сроков", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show($"Отметить срок «{item.Title}» исполненным?", "Контроль сроков", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            await using var db = CreateDb();
            await new DeadlineService(db).SetStatusAsync(item.DeadlineId, "Completed");
            await LogActionAsync("Исполнен", "Срок", item.DeadlineId, item.Title);
            await LoadDeadlinesAsync(); await RefreshDashboardAsync();
        }
        catch (Exception ex) { ShowError("Не удалось изменить статус срока", ex); }
    }

    private async void RescheduleDeadline_Click(object sender, RoutedEventArgs e)
    {
        if (DeadlinesGrid.SelectedItem is not DeadlineRow item)
        {
            MessageBox.Show("Сначала выберите срок в списке.", "Контроль сроков", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!DateOnly.TryParseExact(item.DueDate, "yyyy-MM-dd", out var currentDate)) currentDate = DateOnly.FromDateTime(DateTime.Today);
        var dialog = new RescheduleDeadlineWindow(currentDate) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await using var db = CreateDb();
            await new DeadlineService(db).RescheduleAsync(item.DeadlineId, dialog.NewDate, dialog.Reason);
            await LogActionAsync("Перенесен", "Срок", item.DeadlineId, $"{item.Title}: {dialog.NewDate:yyyy-MM-dd}. Причина: {dialog.Reason}");
            await LoadDeadlinesAsync();
        }
        catch (Exception ex) { ShowError("Не удалось перенести срок", ex); }
    }

    private async void DeadlineDetails_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DeadlinesGrid.SelectedItem is not DeadlineRow item) return;
        try
        {
            await using var db = CreateDb();
            var history = await new DeadlineService(db).GetHistoryAsync(item.DeadlineId);
            var changes = history.Count == 0 ? "Переносов не было." : string.Join("\n", history.Select(h => $"{h.OldDueDate} → {h.NewDueDate}: {h.ChangeReason}"));
            MessageBox.Show($"Название: {item.Title}\nДата: {item.DueDate}\nСтатус: {item.StatusText}\nСвязь: {item.LinkText}\nОписание: {item.Description}\n\nИстория переносов:\n{changes}",
                "Карточка срока", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Не удалось открыть срок", ex); }
    }

    private async void RefreshDeadlines_Click(object sender, RoutedEventArgs e) => await LoadDeadlinesAsync();

    private static string LinkName(DeadlineLink? link, IReadOnlyDictionary<long, string> clients,
        IReadOnlyDictionary<long, string> cases, IReadOnlyDictionary<long, string> assignments)
    {
        if (link?.ClientId is long clientId && clients.TryGetValue(clientId, out var client)) return $"Клиент: {client}";
        if (link?.CaseId is long caseId && cases.TryGetValue(caseId, out var caseNumber)) return $"Дело: {caseNumber}";
        if (link?.AssignmentId is long assignmentId && assignments.TryGetValue(assignmentId, out var assignmentNumber)) return $"Поручение: {assignmentNumber}";
        return "Связь не найдена";
    }

    private static string CategoryName(string code) => code switch { "УД" => "Уголовное", "ГД" => "Гражданское", "АД" => "Административное", "ИС" => "Иное судебное", _ => code };
    private static string ContractStatusName(string status) => status switch { "None" => "Без договора", "Planned" => "Планируется", "Signed" => "Заключен", _ => status };

    private static string StatusName(string status) => status switch
    {
        "Pending" => "Ожидает", "InProgress" => "В работе", "Completed" => "Исполнено",
        "Overdue" => "Просрочено", "Cancelled" => "Отменено", _ => status
    };

    private void ShowError(string title, Exception ex) => MessageBox.Show($"{title}.\n\n{ex.Message}",
        "IRGIZBAYEV LAW", MessageBoxButton.OK, MessageBoxImage.Error);

    private sealed record ClientRow(long ClientId, string FullName, string Iin, string BirthDate, string Contacts, string Address);
    private sealed record AuditRow(string EventDate, string ActionType, string ObjectType, string Description);
    private sealed record ContractRow(string ContractNumber, string ContractDate, string ClientName, string SignedBy, string Amount, string StatusText);
    private sealed record TransferRow(long TransferId, string TransferDate, string FromParty, string ToParty, long Amount, bool IsReversed)
    {
        public string FromPartyText => FromParty == "User" ? "Пользователь" : "Партнер";
        public string ToPartyText => ToParty == "User" ? "Пользователь" : "Партнер";
        public string AmountTenge => (Amount / 100m).ToString("N2", CultureInfo.CurrentCulture);
        public string StatusText => IsReversed ? "Отменена сторно" : "Проведена";
    }
        private sealed record PaymentRow(long PaymentId, string PaymentDate, string ClientName, long Amount, string ReceivedBy, bool IsReversed)
    {
        public string AmountTenge => (Amount / 100m).ToString("N2", CultureInfo.CurrentCulture);
        public string ReceiverText => ReceivedBy == "User" ? "Пользователь" : "Партнер";
        public string StatusText => IsReversed ? "Отменен сторно" : "Проведен";
    }
    private sealed record DocumentRow(long DocumentId, string FileName, string LinkedTo, long FileSize, string Sha256, string RelativePath);
    private sealed record DeadlineRow(long DeadlineId, string Title, string DueDate, string StatusText, string LinkText, string Description);
    private sealed record CaseRow(long CaseId, string CaseNumber, string ClientName, string CategoryName, string Title, string CourtName, int Year, string ServicePrice, string ContractStatusText);
    private sealed record AssignmentRow(long AssignmentId, string AssignmentNumber, string ClientName, string Title, int Year, string ServicePrice, string ContractStatusText);
}

internal sealed class ClientEntryWindow : Window
{
    private readonly TextBox _name = new(); private readonly TextBox _iin = new();
    private readonly TextBox _birth = new(); private readonly TextBox _address = new();
    public string FullName => _name.Text.Trim(); public string? Iin => EmptyToNull(_iin.Text);
    public string? BirthDate => EmptyToNull(_birth.Text); public string? Address => EmptyToNull(_address.Text);

    public ClientEntryWindow(Client? existing = null)
    {
        Title = existing is null ? "Новый клиент" : "Редактировать клиента"; Width = 460; Height = 360; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(22) };
        if (existing is not null) { _name.Text = existing.FullName; _iin.Text = existing.Iin ?? ""; _birth.Text = existing.BirthDate ?? ""; _address.Text = existing.Address ?? ""; }
        AddField(panel, "ФИО *", _name); AddField(panel, "ИИН", _iin); AddField(panel, "Дата рождения (ГГГГ-ММ-ДД)", _birth); AddField(panel, "Адрес", _address);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var save = new Button { Content = existing is null ? "Сохранить" : "Сохранить изменения", Width = 150, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (FullName.Length == 0) { MessageBox.Show("Укажите ФИО клиента."); return; } DialogResult = true; };
        var cancel = new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true };
        buttons.Children.Add(save); buttons.Children.Add(cancel); panel.Children.Add(buttons); Content = panel;
    }
    private static void AddField(Panel panel, string label, TextBox box)
    { panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4), Foreground = System.Windows.Media.Brushes.DimGray }); box.Height = 30; box.Padding = new Thickness(7, 4, 7, 4); panel.Children.Add(box); }
    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed class DeadlineEntryWindow : Window
{
    private readonly string _databasePath;
    private readonly TextBox _title = new(); private readonly TextBox _description = new(); private readonly DatePicker _date = new() { SelectedDate = DateTime.Today.AddDays(7) };
    private readonly ComboBox _target = new();
    private readonly int[] _reminderDays;
    public string TitleValue => _title.Text.Trim(); public string? Description => string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim();
    public DateTime DueDate => _date.SelectedDate ?? DateTime.Today;
    private DeadlineTargetOption? SelectedTarget => _target.SelectedItem as DeadlineTargetOption;
    public bool HasLink => SelectedTarget is not null;
    public DeadlineLinkInput Link => SelectedTarget is { } target ? new DeadlineLinkInput(target.ClientId, target.CaseId, target.AssignmentId) : new DeadlineLinkInput();

    public DeadlineEntryWindow(string databasePath, int[] reminderDays)
    {
        _databasePath = databasePath; _reminderDays = reminderDays;
        Title = "Новый срок"; Width = 480; Height = 390; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(22) };
        AddField(panel, "Название срока *", _title); AddField(panel, "Описание", _description);
        panel.Children.Add(new TextBlock { Text = "Конечная дата *", Margin = new Thickness(0, 8, 0, 4) }); panel.Children.Add(_date);
        panel.Children.Add(new TextBlock { Text = "Напоминания за: " + string.Join(", ", _reminderDays) + " дн. до срока (0 — в день срока)", Margin = new Thickness(0, 8, 0, 4), Foreground = System.Windows.Media.Brushes.DimGray });
        panel.Children.Add(new TextBlock { Text = "Связать с клиентом, делом или поручением *", Margin = new Thickness(0, 8, 0, 4) }); _target.DisplayMemberPath = "Label"; panel.Children.Add(_target);
        Loaded += async (_, _) =>
        {
            try
            {
                await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=True").Options);
                var options = new List<DeadlineTargetOption>();
                options.AddRange(await db.Clients.AsNoTracking().Where(x => !x.IsArchived).OrderBy(x => x.FullName).Select(x => new DeadlineTargetOption(x.ClientId, null, null, "Клиент: " + x.FullName)).ToListAsync());
                options.AddRange(await db.Cases.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new DeadlineTargetOption(null, x.CaseId, null, "Дело: " + x.CaseNumber + " — " + x.Title + " (" + x.Client!.FullName + ")")).ToListAsync());
                options.AddRange(await db.Assignments.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new DeadlineTargetOption(null, null, x.AssignmentId, "Поручение: " + x.AssignmentNumber + " — " + x.Title + " (" + x.Client!.FullName + ")")).ToListAsync());
                _target.ItemsSource = options; if (options.Count > 0) _target.SelectedIndex = 0;
            }
            catch (Exception ex) { MessageBox.Show($"Не удалось загрузить список клиентов.\n\n{ex.Message}"); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var save = new Button { Content = "Сохранить", Width = 100, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (TitleValue.Length == 0 || !HasLink) { MessageBox.Show("Укажите название срока и связь с клиентом, делом или поручением."); return; } DialogResult = true; };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true }); panel.Children.Add(buttons); Content = panel;
    }
    private static void AddField(Panel panel, string label, TextBox box)
    { panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4) }); box.Height = 30; panel.Children.Add(box); }
}


internal abstract class WorkEntryWindowBase : Window
{
    protected readonly string DatabasePath;
    protected readonly long? ExistingClientId;
    protected readonly ComboBox Clients = new();
    protected readonly TextBox TitleBox = new();
    protected readonly TextBox YearBox = new() { Text = DateTime.Now.Year.ToString() };
    protected readonly TextBox PriceBox = new() { Text = "0" };
    protected readonly ComboBox ContractBox = new();
    public long ClientId => (long)(Clients.SelectedValue ?? 0L);
    public string TitleValue => TitleBox.Text.Trim();
    public int? YearValue => int.TryParse(YearBox.Text, out var y) ? y : null;
    public long ServicePrice => string.IsNullOrWhiteSpace(PriceBox.Text) ? 0 : FinanceInput.TryTenge(PriceBox.Text, out var v) ? v : -1;
    public string ContractStatus => (ContractBox.SelectedValue?.ToString()) ?? "None";

    protected WorkEntryWindowBase(string databasePath, string title, long? existingClientId = null)
    {
        ExistingClientId = existingClientId;
        DatabasePath = databasePath; Title = title; Width = 520; Height = 560; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        ContractBox.ItemsSource = new[] { new KeyValuePair<string,string>("None", "Без договора"), new("Planned", "Договор планируется"), new("Signed", "Договор заключен") };
        ContractBox.DisplayMemberPath = "Value"; ContractBox.SelectedValuePath = "Key"; ContractBox.SelectedIndex = 0;
        Loaded += async (_, _) =>
        {
            try
            {
                await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={DatabasePath};Foreign Keys=True").Options);
                Clients.DisplayMemberPath = "FullName"; Clients.SelectedValuePath = "ClientId";
                Clients.ItemsSource = await db.Clients.AsNoTracking().Where(x => !x.IsArchived).OrderBy(x => x.FullName).ToListAsync();
                if (Clients.Items.Count > 0) Clients.SelectedIndex = 0;
                if (ExistingClientId.HasValue) { Clients.SelectedValue = ExistingClientId.Value; Clients.IsEnabled = false; }
            }
            catch (Exception ex) { MessageBox.Show($"Не удалось загрузить список клиентов: {ex.Message}"); }
        };
    }

    protected void BuildForm(params (string Label, FrameworkElement Control)[] fields)
    {
        var panel = new StackPanel { Margin = new Thickness(22) };
        foreach (var (label, control) in fields)
        {
            panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4), Foreground = System.Windows.Media.Brushes.DimGray });
            control.Height = 30; if (control is TextBox tb) tb.Padding = new Thickness(7, 4, 7, 4); panel.Children.Add(control);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var save = new Button { Content = Title.StartsWith("Редактировать", StringComparison.Ordinal) ? "Сохранить" : "Создать", Width = 100, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) =>
        {
            if (ClientId <= 0) { MessageBox.Show("Сначала создайте карточку клиента."); return; }
            if (TitleValue.Length == 0) { MessageBox.Show("Заполните наименование."); return; }
            if (YearValue is null or < 2000 or > 2100) { MessageBox.Show("Укажите корректный год от 2000 до 2100."); return; }
            if (ServicePrice < 0) { MessageBox.Show("Стоимость должна быть целым неотрицательным числом."); return; }
            DialogResult = true;
        };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true });
        panel.Children.Add(buttons);
        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel
        };
    }
}

internal sealed class CaseEntryWindow : WorkEntryWindowBase
{
    private readonly ComboBox _category = new(); private readonly TextBox _court = new();
    public string CategoryCode => _category.SelectedValue?.ToString() ?? "ГД";
    public string? CourtName => string.IsNullOrWhiteSpace(_court.Text) ? null : _court.Text.Trim();
    public CaseEntryWindow(string databasePath, LegalCase? existing = null) : base(databasePath, existing is null ? "Новое судебное дело" : "Редактировать судебное дело", existing?.ClientId)
    {
        if (existing is not null)
        {
            TitleBox.Text = existing.Title; _court.Text = existing.CourtName ?? "";
            YearBox.Text = existing.Year.ToString(); PriceBox.Text = (existing.ServicePrice / 100m).ToString("N2", CultureInfo.CurrentCulture);
            ContractBox.SelectedValue = existing.ContractStatus;
        }
        _category.ItemsSource = new[] { new KeyValuePair<string,string>("УД", "Уголовное дело"), new("ГД", "Гражданское дело"), new("АД", "Административное дело"), new("ИС", "Иное судебное дело") };
        _category.DisplayMemberPath = "Value"; _category.SelectedValuePath = "Key"; _category.SelectedIndex = 1;
        if (existing is not null) { _category.SelectedValue = existing.CategoryCode; _category.IsEnabled = false; YearBox.IsEnabled = false; }
        BuildForm(("Клиент *", Clients), ("Направление *", _category), ("Наименование дела *", TitleBox), ("Суд", _court), ("Год регистрации", YearBox), ("Стоимость услуг, ₸", PriceBox), ("Договор", ContractBox));
    }
}

internal sealed class AssignmentEntryWindow : WorkEntryWindowBase
{
    public AssignmentEntryWindow(string databasePath, Assignment? existing = null) : base(databasePath, existing is null ? "Новое отдельное поручение" : "Редактировать отдельное поручение", existing?.ClientId)
    {
        if (existing is not null)
        {
            TitleBox.Text = existing.Title; YearBox.Text = existing.Year.ToString();
            PriceBox.Text = existing.ServicePrice.ToString(); ContractBox.SelectedValue = existing.ContractStatus;
            YearBox.IsEnabled = false;
        }
        BuildForm(("Клиент *", Clients), ("Содержание поручения *", TitleBox), ("Год регистрации", YearBox), ("Стоимость услуги, ₸", PriceBox), ("Договор", ContractBox));
    }
}


internal sealed class RescheduleDeadlineWindow : Window
{
    private readonly DatePicker _date = new();
    private readonly TextBox _reason = new();
    public DateOnly NewDate => DateOnly.FromDateTime(_date.SelectedDate ?? DateTime.Today);
    public string Reason => _reason.Text.Trim();

    public RescheduleDeadlineWindow(DateOnly currentDate)
    {
        Title = "Перенос срока"; Width = 440; Height = 250; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Новая дата срока *", Margin = new Thickness(0, 0, 0, 5) });
        _date.SelectedDate = currentDate.ToDateTime(TimeOnly.MinValue); panel.Children.Add(_date);
        panel.Children.Add(new TextBlock { Text = "Причина переноса *", Margin = new Thickness(0, 12, 0, 5) });
        _reason.Height = 32; panel.Children.Add(_reason);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var save = new Button { Content = "Сохранить перенос", Width = 140, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (Reason.Length == 0) { MessageBox.Show("Укажите причину переноса."); return; } DialogResult = true; };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true });
        panel.Children.Add(buttons); Content = panel;
    }
}


internal sealed record DeadlineTargetOption(long? ClientId, long? CaseId, long? AssignmentId, string Label);

internal sealed record DocumentTargetOption(long? ClientId, long? CaseId, long? AssignmentId, string Label);

internal sealed class DocumentEntryWindow : Window
{
    private readonly string _databasePath;
    private readonly TextBox _file = new() { IsReadOnly = true };
    private readonly ComboBox _target = new();
    public string FilePath => _file.Text;
    private DocumentTargetOption? SelectedTarget => _target.SelectedItem as DocumentTargetOption;
    public long? ClientId => SelectedTarget?.ClientId;
    public long? CaseId => SelectedTarget?.CaseId;
    public long? AssignmentId => SelectedTarget?.AssignmentId;

    public DocumentEntryWindow(string databasePath)
    {
        _databasePath = databasePath;
        Title = "Добавить документ в архив"; Width = 540; Height = 300; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Файл *", Margin = new Thickness(0, 4, 0, 5) });
        var choose = new Button { Content = "Выбрать файл…", Width = 140, Height = 32, HorizontalAlignment = HorizontalAlignment.Left };
        choose.Click += (_, _) =>
        {
            var picker = new OpenFileDialog { Title = "Выберите документ", Filter = "Документы и изображения|*.pdf;*.doc;*.docx;*.rtf;*.odt;*.xls;*.xlsx;*.jpg;*.jpeg;*.png;*.tif;*.tiff|Все файлы|*.*" };
            if (picker.ShowDialog(this) == true) _file.Text = picker.FileName;
        };
        panel.Children.Add(choose); _file.Margin = new Thickness(0, 5, 0, 0); panel.Children.Add(_file);
        panel.Children.Add(new TextBlock { Text = "Связать с клиентом, делом или поручением", Margin = new Thickness(0, 14, 0, 5) });
        _target.DisplayMemberPath = "Label"; panel.Children.Add(_target);
        Loaded += async (_, _) =>
        {
            try
            {
                await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=True").Options);
                var options = new List<DocumentTargetOption> { new(null, null, null, "Без связи — общий архив") };
                options.AddRange(await db.Clients.AsNoTracking().Where(x => !x.IsArchived).OrderBy(x => x.FullName).Select(x => new DocumentTargetOption(x.ClientId, null, null, "Клиент: " + x.FullName)).ToListAsync());
                options.AddRange(await db.Cases.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new DocumentTargetOption(null, x.CaseId, null, "Дело: " + x.CaseNumber + " — " + x.Title + " (" + x.Client!.FullName + ")")).ToListAsync());
                options.AddRange(await db.Assignments.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new DocumentTargetOption(null, null, x.AssignmentId, "Поручение: " + x.AssignmentNumber + " — " + x.Title + " (" + x.Client!.FullName + ")")).ToListAsync());
                _target.ItemsSource = options; _target.SelectedIndex = 0;
            }
            catch (Exception ex) { MessageBox.Show($"Не удалось загрузить список связей.\n\n{ex.Message}"); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var save = new Button { Content = "Добавить в архив", Width = 140, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (string.IsNullOrWhiteSpace(FilePath) || !File.Exists(FilePath)) { MessageBox.Show("Сначала выберите существующий файл."); return; } DialogResult = true; };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true });
        panel.Children.Add(buttons); Content = panel;
    }
}


internal sealed record FinanceMatterOption(long? CaseId, long? AssignmentId, string Label);

internal static class FinanceInput
{
    public static bool TryPercent(string value, out int basisPoints)
    {
        basisPoints = 0;
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out var percent) || percent < 0 || percent > 100) return false;
        basisPoints = (int)decimal.Round(percent * 100m, 0, MidpointRounding.AwayFromZero);
        return true;
    }
    public static bool TryTenge(string value, out long tiyn)
    {
        tiyn = 0;
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) || amount <= 0) return false;
        try { tiyn = checked((long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero)); return tiyn > 0; }
        catch (OverflowException) { return false; }
    }
}

internal sealed class FinancialTermsEntryWindow : Window
{
    private readonly string _databasePath;
    private readonly ComboBox _matter = new(), _party = new();
    private readonly DatePicker _date = new() { SelectedDate = DateTime.Today };
    private readonly TextBox _tax = new() { Text = "0" }, _userShare = new() { Text = "50" };
    public FinanceMatterOption? SelectedMatter => _matter.SelectedItem as FinanceMatterOption;
    public DateOnly ValidFrom => DateOnly.FromDateTime(_date.SelectedDate ?? DateTime.Today);
    public string ContractParty => _party.SelectedValue?.ToString() ?? "None";
    public int TaxRateBps => FinanceInput.TryPercent(_tax.Text, out var v) ? v : -1;
    public int UserShareBps => FinanceInput.TryPercent(_userShare.Text, out var v) ? v : -1;

    public FinancialTermsEntryWindow(string databasePath)
    {
        _databasePath = databasePath; Title = "Финансовые условия"; Width = 520; Height = 390; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Дело или поручение *", Margin = new Thickness(0, 4, 0, 5) }); _matter.DisplayMemberPath = "Label"; panel.Children.Add(_matter);
        panel.Children.Add(new TextBlock { Text = "Кем заключен договор *", Margin = new Thickness(0, 12, 0, 5) });
        _party.ItemsSource = new[] { new KeyValuePair<string,string>("None","Договора нет"), new("User","Пользователем"), new("Partner","Партнером") };
        _party.DisplayMemberPath = "Value"; _party.SelectedValuePath = "Key"; _party.SelectedIndex = 0; panel.Children.Add(_party);
        panel.Children.Add(new TextBlock { Text = "Ставка удержания, % (укажите по вашему договору)", Margin = new Thickness(0, 12, 0, 5) }); panel.Children.Add(_tax);
        panel.Children.Add(new TextBlock { Text = "Доля пользователя, % (партнер получает остаток)", Margin = new Thickness(0, 10, 0, 5) }); panel.Children.Add(_userShare);
        panel.Children.Add(new TextBlock { Text = "Действуют с даты *", Margin = new Thickness(0, 10, 0, 5) }); panel.Children.Add(_date);
        Loaded += async (_, _) =>
        {
            try
            {
                await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=True").Options);
                var options = new List<FinanceMatterOption>();
                options.AddRange(await db.Cases.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new FinanceMatterOption(x.CaseId, null, "Дело: " + x.CaseNumber + " — " + x.Title + " (" + x.Client!.FullName + ")")).ToListAsync());
                options.AddRange(await db.Assignments.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new FinanceMatterOption(null, x.AssignmentId, "Поручение: " + x.AssignmentNumber + " — " + x.Title + " (" + x.Client!.FullName + ")")).ToListAsync());
                _matter.ItemsSource = options; if (options.Count > 0) _matter.SelectedIndex = 0;
            }
            catch (Exception ex) { MessageBox.Show($"Не удалось загрузить список дел.\n\n{ex.Message}"); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "Сохранить условия", Width = 150, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (SelectedMatter is null || TaxRateBps < 0 || UserShareBps < 0 || (ContractParty == "None" && TaxRateBps != 0)) { MessageBox.Show("Выберите дело и проверьте ставки. Для варианта «Договора нет» ставка должна быть 0%."); return; } DialogResult = true; };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true }); panel.Children.Add(buttons); Content = panel;
    }
}

internal sealed class PaymentAllocationInput(FinanceMatterOption matter)
{
    public long? CaseId { get; } = matter.CaseId;
    public long? AssignmentId { get; } = matter.AssignmentId;
    public string Label { get; } = matter.Label;
    public string AmountText { get; set; } = "";
}

internal sealed class PaymentEntryWindow : Window
{
    private readonly string _databasePath;
    private readonly ComboBox _client = new(), _receiver = new();
    private readonly DatePicker _date = new() { SelectedDate = DateTime.Today };
    private readonly TextBox _reference = new(), _notes = new();
    private readonly DataGrid _allocationGrid = new()
    {
        Height = 210,
        AutoGenerateColumns = false,
        CanUserAddRows = false,
        IsReadOnly = false,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
        Margin = new Thickness(0, 2, 0, 2)
    };
    private readonly TextBlock _totalText = new()
    {
        Text = "0,00 ₸",
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 4, 0, 0)
    };

    public long ClientId => (long)(_client.SelectedValue ?? 0L);
    public DateOnly PaymentDate => DateOnly.FromDateTime(_date.SelectedDate ?? DateTime.Today);
    public string ReceivedBy => _receiver.SelectedValue?.ToString() ?? "User";
    public string? ReferenceNumber => string.IsNullOrWhiteSpace(_reference.Text) ? null : _reference.Text.Trim();
    public string? Notes => string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim();
    private List<PaymentAllocationInput> AllocationRows =>
        (_allocationGrid.ItemsSource as IEnumerable<PaymentAllocationInput>)?.ToList() ?? [];
    public bool HasInvalidAllocationAmounts => AllocationRows.Any(x =>
        !string.IsNullOrWhiteSpace(x.AmountText) && !FinanceInput.TryTenge(x.AmountText, out _));
    public IReadOnlyList<PaymentAllocationDraft> Allocations => ReadAllocations();
    public long AmountTiyn => Allocations.Sum(x => x.Amount);

    public PaymentEntryWindow(string databasePath)
    {
        _databasePath = databasePath; Title = "Новое поступление"; Width = 760; Height = 650;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(22) };
        Add(panel, "Клиент *", _client); _client.DisplayMemberPath = "FullName"; _client.SelectedValuePath = "ClientId";
        panel.Children.Add(new TextBlock
        {
            Text = "Укажите сумму, относящуюся к каждому делу или поручению. Итог поступления будет рассчитан по строкам.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 5),
            Foreground = System.Windows.Media.Brushes.DimGray
        });
        _allocationGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Дело или поручение",
            Binding = new System.Windows.Data.Binding(nameof(PaymentAllocationInput.Label)),
            IsReadOnly = true,
            Width = new DataGridLength(2, DataGridLengthUnitType.Star)
        });
        _allocationGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Сумма, ₸",
            Binding = new System.Windows.Data.Binding(nameof(PaymentAllocationInput.AmountText))
            {
                Mode = System.Windows.Data.BindingMode.TwoWay,
                UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged
            },
            Width = new DataGridLength(1, DataGridLengthUnitType.Star)
        });
        Add(panel, "Распределение поступления *", _allocationGrid);
        panel.Children.Add(new TextBlock { Text = "Итого поступление:", Margin = new Thickness(0, 3, 0, 0) });
        panel.Children.Add(_totalText);
        Add(panel, "Дата поступления *", _date);
        Add(panel, "Кому поступили деньги *", _receiver);
        _receiver.ItemsSource = new[] { new KeyValuePair<string,string>("User","Пользователю"), new("Partner","Партнеру") };
        _receiver.DisplayMemberPath = "Value"; _receiver.SelectedValuePath = "Key"; _receiver.SelectedIndex = 0;
        Add(panel, "Номер чека / ссылки на платеж", _reference); Add(panel, "Примечание", _notes);
        _allocationGrid.CellEditEnding += (_, _) => Dispatcher.BeginInvoke(new Action(UpdateTotal));
        _client.SelectionChanged += async (_, _) => await LoadMattersAsync();
        Loaded += async (_, _) =>
        {
            try
            {
                await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=True").Options);
                _client.ItemsSource = await db.Clients.AsNoTracking().Where(x => !x.IsArchived).OrderBy(x => x.FullName).ToListAsync();
                if (_client.Items.Count > 0) _client.SelectedIndex = 0;
            }
            catch (Exception ex) { MessageBox.Show($"Не удалось загрузить клиентов.\n\n{ex.Message}"); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "Сохранить поступление", Width = 170, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) =>
        {
            _allocationGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            _allocationGrid.CommitEdit(DataGridEditingUnit.Row, true);
            UpdateTotal();
            var allocations = ReadAllocations();
            if (ClientId <= 0 || HasInvalidAllocationAmounts || allocations.Count == 0)
            {
                MessageBox.Show("Выберите клиента и укажите положительные суммы по одному или нескольким делам/поручениям. Проверьте формат сумм.");
                return;
            }
            DialogResult = true;
        };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true }); panel.Children.Add(buttons); Content = panel;
    }

    private List<PaymentAllocationDraft> ReadAllocations()
    {
        var result = new List<PaymentAllocationDraft>();
        foreach (var row in AllocationRows)
            if (FinanceInput.TryTenge(row.AmountText, out var amount))
                result.Add(new PaymentAllocationDraft(row.CaseId, row.AssignmentId, amount));
        return result;
    }

    private void UpdateTotal()
    {
        var total = AllocationRows.Sum(x => FinanceInput.TryTenge(x.AmountText, out var amount) ? amount / 100m : 0m);
        _totalText.Text = total.ToString("N2", CultureInfo.CurrentCulture) + " ₸";
    }

    private async Task LoadMattersAsync()
    {
        if (ClientId <= 0 || !IsLoaded) return;
        try
        {
            await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=True").Options);
            var matters = new List<FinanceMatterOption>();
            matters.AddRange(await db.Cases.AsNoTracking().Where(x => !x.IsVoided && x.ClientId == ClientId).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new FinanceMatterOption(x.CaseId, null, "Дело: " + x.CaseNumber + " — " + x.Title)).ToListAsync());
            matters.AddRange(await db.Assignments.AsNoTracking().Where(x => !x.IsVoided && x.ClientId == ClientId).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new FinanceMatterOption(null, x.AssignmentId, "Поручение: " + x.AssignmentNumber + " — " + x.Title)).ToListAsync());
            _allocationGrid.ItemsSource = matters.Select(x => new PaymentAllocationInput(x)).ToList();
            UpdateTotal();
        }
        catch (Exception ex) { MessageBox.Show($"Не удалось загрузить дела клиента.\n\n{ex.Message}"); }
    }

    private static void Add(Panel panel, string label, FrameworkElement control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 4), Foreground = System.Windows.Media.Brushes.DimGray });
        if (control is TextBox tb) { tb.Height = 30; tb.Padding = new Thickness(7, 4, 7, 4); }
        panel.Children.Add(control);
    }
}

internal sealed class ContractEntryWindow : Window
{
    private readonly string _databasePath;
    private readonly ComboBox _client = new(), _signedBy = new();
    private readonly TextBox _number = new(), _amount = new(), _notes = new();
    private readonly DatePicker _date = new() { SelectedDate = DateTime.Today };
    public long ClientId => (long)(_client.SelectedValue ?? 0L);
    public string? ContractNumber => string.IsNullOrWhiteSpace(_number.Text) ? null : _number.Text.Trim();
    public DateOnly? ContractDate => _date.SelectedDate is DateTime value ? DateOnly.FromDateTime(value) : null;
    public string SignedBy => _signedBy.SelectedValue?.ToString() ?? "User";
    public string? Notes => string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim();
    public long? AmountTiyn
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_amount.Text)) return null;
            if (!decimal.TryParse(_amount.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) || amount < 0) return -1;
            try { return checked((long?)decimal.ToInt64(decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero))); }
            catch (OverflowException) { return -1; }
        }
    }

    public ContractEntryWindow(string databasePath)
    {
        _databasePath = databasePath; Title = "Новый договор"; Width = 500; Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(22) };
        Add(panel, "Клиент *", _client); _client.DisplayMemberPath = "FullName"; _client.SelectedValuePath = "ClientId";
        Add(panel, "Номер договора", _number);
        Add(panel, "Дата договора", _date);
        Add(panel, "Кем заключен *", _signedBy);
        _signedBy.ItemsSource = new[] { new KeyValuePair<string,string>("User","Пользователем"), new("Partner","Партнером") };
        _signedBy.DisplayMemberPath = "Value"; _signedBy.SelectedValuePath = "Key"; _signedBy.SelectedIndex = 0;
        Add(panel, "Сумма договора, ₸ (необязательно)", _amount);
        Add(panel, "Примечание", _notes);
        Loaded += async (_, _) =>
        {
            try
            {
                await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=True").Options);
                _client.ItemsSource = await db.Clients.AsNoTracking().Where(x => !x.IsArchived).OrderBy(x => x.FullName).ToListAsync();
                if (_client.Items.Count > 0) _client.SelectedIndex = 0;
            }
            catch (Exception ex) { MessageBox.Show($"Не удалось загрузить клиентов.\n\n{ex.Message}"); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "Сохранить договор", Width = 150, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (ClientId <= 0 || AmountTiyn == -1) { MessageBox.Show("Выберите клиента и проверьте сумму договора."); return; } DialogResult = true; };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true }); panel.Children.Add(buttons); Content = panel;
    }

    private static void Add(Panel panel, string label, FrameworkElement control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 4), Foreground = System.Windows.Media.Brushes.DimGray });
        if (control is TextBox tb) { tb.Height = 30; tb.Padding = new Thickness(7, 4, 7, 4); }
        panel.Children.Add(control);
    }
}


internal sealed class DocumentRegistrationEntryWindow : Window
{
    private readonly string _databasePath;
    private readonly ComboBox _matter = new(), _direction = new();
    private readonly DatePicker _registrationDate = new() { SelectedDate = DateTime.Today };
    private readonly DatePicker _documentDate = new();
    private readonly TextBox _sender = new(), _notes = new();
    public FinanceMatterOption? SelectedMatter => _matter.SelectedItem as FinanceMatterOption;
    public string Direction => _direction.SelectedValue?.ToString() ?? "Other";
    public DateTime RegistrationDate => _registrationDate.SelectedDate ?? DateTime.Today;
    public DateOnly? DocumentDate => _documentDate.SelectedDate is DateTime date ? DateOnly.FromDateTime(date) : null;
    public string? SenderRecipient => string.IsNullOrWhiteSpace(_sender.Text) ? null : _sender.Text.Trim();
    public string? Notes => string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim();

    public DocumentRegistrationEntryWindow(string databasePath)
    {
        _databasePath = databasePath; Title = "Регистрация документа"; Width = 520; Height = 470;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(22) };
        Add(panel, "Дело или поручение *", _matter); _matter.DisplayMemberPath = "Label";
        Add(panel, "Направление *", _direction);
        _direction.ItemsSource = new[] { new KeyValuePair<string,string>("Incoming","Входящий"), new("Outgoing","Исходящий"), new("Other","Иное") };
        _direction.DisplayMemberPath = "Value"; _direction.SelectedValuePath = "Key"; _direction.SelectedIndex = 0;
        Add(panel, "Дата регистрации *", _registrationDate); Add(panel, "Дата документа", _documentDate);
        Add(panel, "Отправитель / получатель", _sender); Add(panel, "Примечание", _notes);
        Loaded += async (_, _) =>
        {
            try
            {
                await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=True").Options);
                var options = new List<FinanceMatterOption>();
                options.AddRange(await db.Cases.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new FinanceMatterOption(x.CaseId, null, "Дело: " + x.CaseNumber + " — " + x.Title + " (" + x.Client!.FullName + ")")).ToListAsync());
                options.AddRange(await db.Assignments.AsNoTracking().Include(x => x.Client).Where(x => !x.IsVoided).OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo).Select(x => new FinanceMatterOption(null, x.AssignmentId, "Поручение: " + x.AssignmentNumber + " — " + x.Title + " (" + x.Client!.FullName + ")")).ToListAsync());
                _matter.ItemsSource = options; if (options.Count > 0) _matter.SelectedIndex = 0;
            }
            catch (Exception ex) { MessageBox.Show($"Не удалось загрузить дела.\n\n{ex.Message}"); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "Зарегистрировать", Width = 130, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (SelectedMatter is null) { MessageBox.Show("Выберите дело или поручение."); return; } DialogResult = true; };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true }); panel.Children.Add(buttons); Content = panel;
    }

    private static void Add(Panel panel, string label, FrameworkElement control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 4), Foreground = System.Windows.Media.Brushes.DimGray });
        if (control is TextBox tb) { tb.Height = 30; tb.Padding = new Thickness(7, 4, 7, 4); }
        panel.Children.Add(control);
    }
}


internal sealed record TransferEntryOption(long DistributionId, string FromParty, string ToParty,
    long Outstanding, string ClientName, string MatterLabel)
{
    public string Label => $"{MatterLabel} — {ClientName}; осталось {Outstanding / 100m:N2} ₸; {(FromParty == "User" ? "пользователь передает партнеру" : "партнер передает пользователю")}";
}

internal sealed class TransferEntryWindow : Window
{
    private readonly string _databasePath;
    private readonly ComboBox _obligation = new();
    private readonly DatePicker _date = new() { SelectedDate = DateTime.Today };
    private readonly TextBox _amount = new(), _notes = new();
    public TransferEntryOption? SelectedObligation => _obligation.SelectedItem as TransferEntryOption;
    public DateOnly TransferDate => DateOnly.FromDateTime(_date.SelectedDate ?? DateTime.Today);
    public long AmountTiyn => FinanceInput.TryTenge(_amount.Text, out var value) ? value : 0;
    public string? Notes => string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim();

    public TransferEntryWindow(string databasePath)
    {
        _databasePath = databasePath; Title = "Фактическая передача между партнерами"; Width = 560; Height = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(22) };
        Add(panel, "Непогашенное обязательство *", _obligation); _obligation.DisplayMemberPath = "Label";
        Add(panel, "Дата передачи *", _date); Add(panel, "Сумма передачи, ₸ *", _amount); Add(panel, "Примечание", _notes);
        Loaded += async (_, _) =>
        {
            try
            {
                await using var db = new PracticeDbContext(new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite($"Data Source={_databasePath};Foreign Keys=True").Options);
                var options = (await new FinanceService(db).GetOpenObligationsAsync()).Select(x =>
                    new TransferEntryOption(x.DistributionId, x.FromParty, x.ToParty, x.Outstanding, x.ClientName, x.MatterLabel)).ToList();
                _obligation.ItemsSource = options; if (options.Count > 0) _obligation.SelectedIndex = 0;
                if (options.Count == 0) MessageBox.Show("Сейчас нет непогашенных обязательств для фактической передачи.");
            }
            catch (Exception ex) { MessageBox.Show($"Не удалось загрузить обязательства.\n\n{ex.Message}"); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "Сохранить передачу", Width = 160, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (SelectedObligation is null || AmountTiyn <= 0 || AmountTiyn > SelectedObligation.Outstanding) { MessageBox.Show("Выберите обязательство и укажите сумму в пределах остатка."); return; } DialogResult = true; };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true }); panel.Children.Add(buttons); Content = panel;
    }

    private static void Add(Panel panel, string label, FrameworkElement control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 4), Foreground = System.Windows.Media.Brushes.DimGray });
        if (control is TextBox tb) { tb.Height = 30; tb.Padding = new Thickness(7, 4, 7, 4); }
        panel.Children.Add(control);
    }
}

internal sealed class PaymentReversalEntryWindow : Window
{
    private readonly DatePicker _date = new() { SelectedDate = DateTime.Today };
    private readonly TextBox _reason = new();
    public DateOnly ReversalDate => DateOnly.FromDateTime(_date.SelectedDate ?? DateTime.Today);
    public string Reason => _reason.Text.Trim();

    public PaymentReversalEntryWindow()
    {
        Title = "Сторно поступления"; Width = 440; Height = 250; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Дата сторно *", Margin = new Thickness(0, 0, 0, 5) }); panel.Children.Add(_date);
        panel.Children.Add(new TextBlock { Text = "Причина *", Margin = new Thickness(0, 12, 0, 5) }); _reason.Height = 32; panel.Children.Add(_reason);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var save = new Button { Content = "Записать сторно", Width = 130, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => { if (Reason.Length == 0) { MessageBox.Show("Укажите причину сторно."); return; } DialogResult = true; };
        buttons.Children.Add(save); buttons.Children.Add(new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true });
        panel.Children.Add(buttons); Content = panel;
    }
}
