using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Scheduler.Core;
using Scheduler.Data;

namespace Scheduler.App;

public sealed class AppointmentRow
{
    public int AppointmentId { get; init; }
    public int RequestId { get; init; }
    public string PatientName { get; init; } = "";
    public string DoctorName { get; init; } = "";
    public string Specialty { get; init; } = "";
    public string StartText { get; init; } = "";
    public string EndText { get; init; } = "";
    public string Cabinet { get; init; } = "";
    public bool IsConfirmed { get; init; }
}

public sealed class DoctorRow
{
    public string FullName { get; init; } = "";
    public string Specialty { get; init; } = "";
    public string DurationText { get; init; } = "";
    public string ShiftText { get; init; } = "";
    public string LunchText { get; init; } = "";
    public string Cabinet { get; init; } = "";
}

public sealed class RequestRow
{
    public int Id { get; init; }
    public string PatientName { get; init; } = "";
    public string Specialty { get; init; } = "";
    public string GroupText { get; init; } = "";
    public string PreferencesText { get; init; } = "";
    public string StatusText { get; init; } = "";
}

public sealed class WaitingRow
{
    public int RequestId { get; init; }
    public string PatientName { get; init; } = "";
    public string Specialty { get; init; } = "";
    public string GroupText { get; init; } = "";
    public string PreferencesText { get; init; } = "";
}

public sealed class BenchmarkRow
{
    public string Metric { get; init; } = "";
    public string Baseline { get; init; } = "";
    public string Developed { get; init; } = "";
    public string Change { get; init; } = "";
}

public sealed class ScheduleViewModel : INotifyPropertyChanged
{
    private const double PxPerMinute = 1.5;
    private static readonly Brush ConfirmedFill = Freeze(Color.FromRgb(0x1D, 0x4E, 0xD8));
    private static readonly Brush FlexibleFill = Freeze(Color.FromRgb(0x60, 0xA5, 0xFA));
    private static readonly Brush FreeFill = Freeze(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly Brush FreeStroke = Freeze(Color.FromRgb(0xE2, 0xE8, 0xF0));
    private static readonly Brush LunchFill = Freeze(Color.FromRgb(0xE2, 0xE8, 0xF0));
    private static readonly Brush MutedText = Freeze(Color.FromRgb(0x64, 0x74, 0x8B));
    private static readonly Brush WhiteText = Freeze(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static Brush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private readonly User _user;
    private readonly string _dbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "schedule.db");
    private readonly string _settingsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scheduler.settings.json");
    private List<Doctor> _doctors = new();
    private List<Request> _requests = new();
    private List<Patient> _patients = new();
    private List<Service> _services = new();
    private ScheduleResult? _result;
    private PlanningHorizon? _horizon;
    private Core.Scheduler? _scheduler;
    private TimeSpan _lastElapsed = TimeSpan.Zero;
    private string _userFullName = "";

    public bool IsAdmin => _user.Role == UserRole.Administrator;
    public string UserInfo => $"{(IsAdmin ? "Администратор" : "Врач")}: {(IsAdmin ? _user.Login : _userFullName)}";

    public ObservableCollection<AppointmentRow> Rows { get; } = new();
    public ObservableCollection<DoctorRow> DoctorRows { get; } = new();
    public ObservableCollection<RequestRow> RequestRows { get; } = new();
    public ObservableCollection<WaitingRow> WaitingRows { get; } = new();
    public ObservableCollection<DoctorColumn> Columns { get; } = new();
    public ObservableCollection<HourMark> HourMarks { get; } = new();
    public ObservableCollection<DayOption> DayOptions { get; } = new();
    public ObservableCollection<BenchmarkRow> BenchmarkRows { get; } = new();

    public ICommand BuildCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand LogoutCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand ReofferCommand { get; }
    public ICommand BenchmarkCommand { get; }

    private sealed record AppSettings(DateTime HorizonStart, double LastElapsedSeconds);

    public ScheduleViewModel(User user)
    {
        _user = user;
        BuildCommand = new RelayCommand(Build);
        ExportCommand = new RelayCommand(Export);
        LogoutCommand = new RelayCommand(Logout);
        CancelCommand = new RelayCommand<AppointmentRow>(Cancel);
        ReofferCommand = new RelayCommand(Reoffer);
        BenchmarkCommand = new RelayCommand(async () => await RunBenchmarkAsync());
        LoadFromDb();
    }

    // ---------- Свойства ----------
    private DateTime? _horizonStart;
    public DateTime? HorizonStart
    {
        get => _horizonStart;
        set { _horizonStart = value; OnChanged(nameof(HorizonStart)); }
    }

    private DayOption? _selectedDay;
    public DayOption? SelectedDay
    {
        get => _selectedDay;
        set { _selectedDay = value; OnChanged(nameof(SelectedDay)); BuildGraph(); }
    }

    private double _graphHeight;
    public double GraphHeight
    {
        get => _graphHeight;
        private set { _graphHeight = value; OnChanged(nameof(GraphHeight)); }
    }

    private string _placedCard = "—";
    public string PlacedCard { get => _placedCard; private set { _placedCard = value; OnChanged(nameof(PlacedCard)); } }

    private string _loadCard = "—";
    public string LoadCard { get => _loadCard; private set { _loadCard = value; OnChanged(nameof(LoadCard)); } }

    private string _emptyCard = "—";
    public string EmptyCard { get => _emptyCard; private set { _emptyCard = value; OnChanged(nameof(EmptyCard)); } }

    private string _gapsCard = "—";
    public string GapsCard { get => _gapsCard; private set { _gapsCard = value; OnChanged(nameof(GapsCard)); } }

    private string _prefCard = "—";
    public string PrefCard { get => _prefCard; private set { _prefCard = value; OnChanged(nameof(PrefCard)); } }

    private string _waitCard = "—";
    public string WaitCard { get => _waitCard; private set { _waitCard = value; OnChanged(nameof(WaitCard)); } }

    private string _timeText = "";
    public string TimeText { get => _timeText; private set { _timeText = value; OnChanged(nameof(TimeText)); } }

    private string _error = "";
    public string Error { get => _error; private set { _error = value; OnChanged(nameof(Error)); } }

    private string _status = "";
    public string Status { get => _status; private set { _status = value; OnChanged(nameof(Status)); } }

    private string _benchmarkConclusion = "Нажмите кнопку для запуска сравнительного эксперимента.";
    public string BenchmarkConclusion
    {
        get => _benchmarkConclusion;
        private set { _benchmarkConclusion = value; OnChanged(nameof(BenchmarkConclusion)); }
    }

    private bool _isBenchmarkRunning;
    public bool IsBenchmarkRunning
    {
        get => _isBenchmarkRunning;
        private set { _isBenchmarkRunning = value; OnChanged(nameof(IsBenchmarkRunning)); }
    }

    // ---------- Загрузка ----------
    private void LoadFromDb()
    {
        try
        {
            using (var db = new ScheduleContext(_dbPath))
            {
                db.Database.EnsureCreated();
                var allDoctors = db.Doctors.ToList();
                var allRequests = db.Requests.ToList();
                _patients = db.Patients.ToList();
                _services = db.Services.ToList();

                if (_user.Role == UserRole.Doctor)
                {
                    var myDoctor = allDoctors.FirstOrDefault(d => d.UserId == _user.Id);
                    _doctors = myDoctor != null ? new List<Doctor> { myDoctor } : new List<Doctor>();
                    _requests = myDoctor != null
                        ? allRequests.Where(r => r.RequiredSpecialty == myDoctor.Specialty).ToList()
                        : new List<Request>();
                    _userFullName = myDoctor?.FullName ?? _user.Login;
                }
                else
                {
                    _doctors = allDoctors;
                    _requests = allRequests;
                    _userFullName = _user.Login;
                }
            }

            var settings = ReadSettings();
            HorizonStart = settings?.HorizonStart ?? DefaultHorizonStart();
            if (settings != null) _lastElapsed = TimeSpan.FromSeconds(settings.LastElapsedSeconds);

            LoadScheduleFromDb();
            RebuildHorizon();
            RefreshAll();
            OnChanged(nameof(UserInfo));
        }
        catch (Exception ex)
        {
            Error = $"Ошибка загрузки: {ex.Message}";
        }
    }

    private DateTime DefaultHorizonStart()
    {
        var dates = _requests.Where(r => r.PreferredDate.HasValue).Select(r => r.PreferredDate!.Value.Date).ToList();
        var anchor = dates.Count > 0 ? dates.Min() : DateTime.Today;
        int toMonday = ((int)anchor.DayOfWeek + 6) % 7;
        return anchor.AddDays(-toMonday);
    }

    private void LoadScheduleFromDb()
    {
        using var db = new ScheduleContext(_dbPath);
        var appointments = db.Appointments.Where(a => a.IsActive).ToList();
        if (_user.Role == UserRole.Doctor && _doctors.Count > 0)
            appointments = appointments.Where(a => a.DoctorId == _doctors[0].Id).ToList();

        _result = new ScheduleResult { Requests = _requests };
        foreach (var a in appointments) _result.Appointments.Add(a);

        var waiting = _requests
            .Where(r => r.Status == RequestStatus.Waiting)
            .OrderBy(r => (int)r.PriorityGroup).ThenBy(r => r.Id);
        foreach (var r in waiting) _result.Waiting.Add(r);
    }

    private void RebuildHorizon()
    {
        var start = (HorizonStart ?? DefaultHorizonStart()).Date;
        _horizon = new PlanningHorizon(start, 5);
        _scheduler = new Core.Scheduler(_horizon, _doctors, new WeightOptions());

        if (_result == null) return;
        foreach (var a in _result.Appointments)
        {
            var d = _doctors.FirstOrDefault(x => x.Id == a.DoctorId);
            if (d != null) _horizon.Occupy(d.Id, d.Cabinet, a.SlotStart);
        }
    }

    // ---------- Построение ----------
    private void Build()
    {
        Error = "";
        Status = "";

        foreach (var r in _requests)
            if (r.Status is RequestStatus.Placed or RequestStatus.Waiting)
                r.Status = RequestStatus.New;

        var v = InputValidator.Validate(_doctors, _requests);
        if (!v.IsValid) { Error = v.Message; return; }

        var start = (HorizonStart ?? DefaultHorizonStart()).Date;
        HorizonStart = start;
        _horizon = new PlanningHorizon(start, 5);
        _scheduler = new Core.Scheduler(_horizon, _doctors, new WeightOptions());

        var pool = _requests.Where(r => r.Status != RequestStatus.Cancelled).ToList();
        var sw = Stopwatch.StartNew();
        _result = _scheduler.Build(pool);
        sw.Stop();
        _lastElapsed = sw.Elapsed;

        SaveToDb();
        SaveSettings();
        LoadScheduleFromDb();
        RebuildHorizon();
        RefreshAll();

        Status = $"Расписание сформировано за {_lastElapsed.TotalSeconds:F2} с. Размещено {_result.Appointments.Count} из {pool.Count} заявок.";
    }

    private void Cancel(AppointmentRow? row)
    {
        if (row is null || _result is null || _scheduler is null) return;
        var a = _result.Appointments.FirstOrDefault(x => x.Id == row.AppointmentId);
        if (a is null) return;

        var answer = MessageBox.Show(
            $"Отменить запись заявки №{a.RequestId} ({row.StartText}, {row.DoctorName})?\n" +
            "Освободившийся слот будет предложен заявкам из листа ожидания.",
            "Отмена записи", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        _scheduler.Cancel(_result, a);
        int reoffered = _scheduler.ReofferWaiting(_result);
        SaveToDb();
        LoadScheduleFromDb();
        RebuildHorizon();
        RefreshAll();

        Status = reoffered > 0
            ? $"Запись отменена. Из листа ожидания размещено заявок: {reoffered}."
            : "Запись отменена. Подходящих заявок в листе ожидания нет.";
    }

    private void Reoffer()
    {
        if (_result is null || _scheduler is null) return;
        if (_result.Waiting.Count == 0) { Status = "Лист ожидания пуст."; return; }

        int placed = _scheduler.ReofferWaiting(_result);
        if (placed > 0)
        {
            SaveToDb();
            LoadScheduleFromDb();
            RebuildHorizon();
            RefreshAll();
            Status = $"Размещено из листа ожидания: {placed}.";
        }
        else
        {
            Status = "Свободных слотов, подходящих заявкам из листа ожидания, нет.";
        }
    }

    // ---------- Сохранение ----------
    private void SaveToDb()
    {
        if (_result is null) return;
        try
        {
            using var db = new ScheduleContext(_dbPath);
            db.Database.EnsureCreated();

            var existing = db.Appointments.ToList();
            foreach (var a in existing.Where(a => a.IsActive)) a.IsActive = false;

            var reqById = db.Requests.ToDictionary(r => r.Id);
            foreach (var r in _result.Requests)
                if (reqById.TryGetValue(r.Id, out var e)) e.Status = r.Status;

            var oldWaiting = db.WaitingList.ToList();
            var createdAt = oldWaiting.ToDictionary(w => w.RequestId, w => w.CreatedAt);
            db.WaitingList.RemoveRange(oldWaiting);
            db.SaveChanges();

            var byId = existing.ToDictionary(a => a.Id);
            foreach (var a in _result.Appointments)
            {
                if (a.Id > 0 && byId.TryGetValue(a.Id, out var e))
                {
                    e.SlotStart = a.SlotStart;
                    e.SlotEnd = a.SlotEnd;
                    e.IsConfirmed = a.IsConfirmed;
                    e.IsActive = true;
                }
                else
                {
                    db.Appointments.Add(new Appointment
                    {
                        RequestId = a.RequestId,
                        DoctorId = a.DoctorId,
                        SlotStart = a.SlotStart,
                        SlotEnd = a.SlotEnd,
                        IsConfirmed = a.IsConfirmed,
                        IsActive = true
                    });
                }
            }

            foreach (var r in _result.Waiting)
                db.WaitingList.Add(new WaitingListItem
                {
                    RequestId = r.Id,
                    CreatedAt = createdAt.GetValueOrDefault(r.Id, DateTime.Now)
                });

            db.SaveChanges();
        }
        catch (Exception ex)
        {
            Error = $"Ошибка сохранения: {ex.Message}";
        }
    }

    private void SaveSettings()
    {
        try
        {
            var settings = new AppSettings((HorizonStart ?? DefaultHorizonStart()).Date, _lastElapsed.TotalSeconds);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings));
        }
        catch (Exception ex)
        {
            Error = $"Ошибка сохранения настроек: {ex.Message}";
        }
    }

    private AppSettings? ReadSettings()
    {
        try
        {
            return File.Exists(_settingsPath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath))
                : null;
        }
        catch
        {
            return null;
        }
    }

    // ---------- Импорт ----------
    public void ImportDoctors(string path)
    {
        Error = "";
        Status = "";
        try
        {
            var imported = CsvImporter.ImportDoctors(path);
            if (imported.Count == 0) { Error = "Файл не содержит данных о врачах."; return; }

            foreach (var d in imported)
            {
                var err = InputValidator.ValidateDoctor(d);
                if (err != null) { Error = $"Импорт отклонён: {err}"; return; }
            }

            using (var db = new ScheduleContext(_dbPath))
            {
                db.Database.EnsureCreated();
                var links = db.Doctors.Where(d => d.UserId != null)
                    .Select(d => new { d.FullName, UserId = d.UserId!.Value }).ToList();

                db.WaitingList.RemoveRange(db.WaitingList);
                db.Appointments.RemoveRange(db.Appointments);
                db.Doctors.RemoveRange(db.Doctors);
                db.SaveChanges();

                db.Doctors.AddRange(imported);
                db.SaveChanges();

                var newDoctors = db.Doctors.ToList();
                foreach (var link in links)
                {
                    var match = newDoctors.FirstOrDefault(d => d.FullName == link.FullName) ?? newDoctors.FirstOrDefault();
                    if (match != null && match.UserId == null) match.UserId = link.UserId;
                }

                var doctorIds = newDoctors.Select(d => d.Id).ToHashSet();
                foreach (var r in db.Requests.ToList())
                {
                    if (r.PreferredDoctorId.HasValue && !doctorIds.Contains(r.PreferredDoctorId.Value))
                        r.PreferredDoctorId = null;
                    r.PriorityGroup = CsvImporter.Classify(r);
                    r.Status = RequestStatus.New;
                }
                db.SaveChanges();
            }

            ReloadAfterImport();
            Status = $"Загружено врачей: {_doctors.Count}. Текущее расписание сброшено — сформируйте его заново.";
        }
        catch (Exception ex)
        {
            Error = $"Импорт врачей: {ex.Message}";
        }
    }

    public void ImportRequests(string path)
    {
        Error = "";
        Status = "";
        try
        {
            var imported = CsvImporter.ImportRequests(path, _services);
            if (imported.Count == 0) { Error = "Файл не содержит заявок."; return; }

            var doctorIds = _doctors.Select(d => d.Id).ToHashSet();
            foreach (var r in imported)
            {
                if (r.PatientId <= 0) { Error = "Импорт отклонён: некорректный код пациента."; return; }
                if (r.PreferredDoctorId.HasValue && !doctorIds.Contains(r.PreferredDoctorId.Value))
                { Error = $"Импорт отклонён: врач с кодом {r.PreferredDoctorId.Value} не найден среди загруженных врачей."; return; }
            }

            using (var db = new ScheduleContext(_dbPath))
            {
                db.Database.EnsureCreated();
                var patientIds = db.Patients.Select(p => p.Id).ToHashSet();
                foreach (var pid in imported.Select(r => r.PatientId).Distinct().Where(pid => !patientIds.Contains(pid)))
                    db.Patients.Add(new Patient { Id = pid, FullName = $"Пациент {pid:D3}" });

                db.WaitingList.RemoveRange(db.WaitingList);
                db.Appointments.RemoveRange(db.Appointments);
                db.Requests.RemoveRange(db.Requests);
                db.SaveChanges();

                db.Requests.AddRange(imported);
                db.SaveChanges();
            }

            ReloadAfterImport();
            Status = $"Загружено заявок: {_requests.Count}. Сформируйте расписание.";
        }
        catch (Exception ex)
        {
            Error = $"Импорт заявок: {ex.Message}";
        }
    }

    private void ReloadAfterImport()
    {
        using (var db = new ScheduleContext(_dbPath))
        {
            var allDoctors = db.Doctors.ToList();
            var allRequests = db.Requests.ToList();
            _patients = db.Patients.ToList();
            _services = db.Services.ToList();

            if (_user.Role == UserRole.Doctor)
            {
                var myDoctor = allDoctors.FirstOrDefault(d => d.UserId == _user.Id);
                _doctors = myDoctor != null ? new List<Doctor> { myDoctor } : new List<Doctor>();
                _requests = myDoctor != null
                    ? allRequests.Where(r => r.RequiredSpecialty == myDoctor.Specialty).ToList()
                    : new List<Request>();
                _userFullName = myDoctor?.FullName ?? _user.Login;
            }
            else
            {
                _doctors = allDoctors;
                _requests = allRequests;
            }
        }

        LoadScheduleFromDb();
        RebuildHorizon();
        RefreshAll();
        OnChanged(nameof(UserInfo));
    }

    // ---------- Экспорт / выход ----------
    private void Export()
    {
        if (_result is null || _result.Appointments.Count == 0)
        { Error = "Сначала сформируйте расписание."; return; }

        var dlg = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "schedule.csv" };
        if (dlg.ShowDialog() == true)
        {
            ScheduleExporter.ToCsv(dlg.FileName, _result, _doctors);
            Status = $"Расписание экспортировано: {dlg.FileName}";
        }
    }

    private void Logout() => LogoutRequested?.Invoke(this, EventArgs.Empty);
    public event EventHandler? LogoutRequested;

    // ---------- Бенчмарк ----------
    private async Task RunBenchmarkAsync()
    {
        if (IsBenchmarkRunning) return;

        IsBenchmarkRunning = true;
        BenchmarkRows.Clear();
        BenchmarkConclusion = "Выполняется сравнительный эксперимент...";
        Error = "";

        try
        {
            await Task.Run(ExecuteBenchmark);
            BenchmarkConclusion = "Эксперимент завершён. Результаты приведены в таблице выше.";
            Status = "Сравнительный эксперимент завершён.";
        }
        catch (Exception ex)
        {
            BenchmarkConclusion = $"Ошибка: {ex.Message}";
            Error = $"Бенчмарк: {ex.Message}";
        }
        finally
        {
            IsBenchmarkRunning = false;
        }
    }

    private void ExecuteBenchmark()
    {
        var monday = new DateTime(2026, 12, 7);

        // Базовый подход
        List<Doctor> docsA;
        List<Request> reqsA;
        using (var db = new ScheduleContext(_dbPath))
        {
            DbSeeder.Seed(db, monday);
            docsA = db.Doctors.ToList();
            reqsA = db.Requests.ToList();
        }

        var hA = new PlanningHorizon(monday, 5);
        var swA = Stopwatch.StartNew();
        var baseRes = BaselineScheduler.Build(reqsA, docsA, hA);
        swA.Stop();
        var mA = ScheduleQuality.Calculate(baseRes, docsA, hA, swA.Elapsed);

        // Разработанный модуль
        List<Doctor> docsB;
        List<Request> reqsB;
        using (var db = new ScheduleContext(_dbPath))
        {
            DbSeeder.Seed(db, monday);
            docsB = db.Doctors.ToList();
            reqsB = db.Requests.ToList();
        }

        var hB = new PlanningHorizon(monday, 5);
        var swB = Stopwatch.StartNew();
        var ourRes = new Core.Scheduler(hB, docsB, new WeightOptions()).Build(reqsB);
        swB.Stop();
        var mB = ScheduleQuality.Calculate(ourRes, docsB, hB, swB.Elapsed);

        // Заполняем таблицу
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            BenchmarkRows.Clear();
            BenchmarkRows.Add(new BenchmarkRow
            {
                Metric = "Размещено заявок",
                Baseline = $"{mA.PlacedCount} ({mA.PlacedShare:F1}%)",
                Developed = $"{mB.PlacedCount} ({mB.PlacedShare:F1}%)",
                Change = $"{mB.PlacedShare - mA.PlacedShare:+0.0;-0.0} п.п."
            });
            BenchmarkRows.Add(new BenchmarkRow
            {
                Metric = "Средняя загрузка врачей",
                Baseline = $"{mA.AverageLoad:F1}%",
                Developed = $"{mB.AverageLoad:F1}%",
                Change = $"{mB.AverageLoad - mA.AverageLoad:+0.0;-0.0} п.п."
            });
            BenchmarkRows.Add(new BenchmarkRow
            {
                Metric = "Незанятых слотов",
                Baseline = mA.EmptySlots.ToString(),
                Developed = mB.EmptySlots.ToString(),
                Change = $"{mB.EmptySlots - mA.EmptySlots:+0;-0}"
            });
            BenchmarkRows.Add(new BenchmarkRow
            {
                Metric = "«Окон» в графике",
                Baseline = mA.Gaps.ToString(),
                Developed = mB.Gaps.ToString(),
                Change = $"{mB.Gaps - mA.Gaps:+0;-0}"
            });
            BenchmarkRows.Add(new BenchmarkRow
            {
                Metric = "Удовлетворено предпочтений",
                Baseline = $"{mA.PreferenceShare:F1}%",
                Developed = $"{mB.PreferenceShare:F1}%",
                Change = $"{mB.PreferenceShare - mA.PreferenceShare:+0.0;-0.0} п.п."
            });
            BenchmarkRows.Add(new BenchmarkRow
            {
                Metric = "Лист ожидания",
                Baseline = mA.WaitingCount.ToString(),
                Developed = mB.WaitingCount.ToString(),
                Change = $"{mB.WaitingCount - mA.WaitingCount:+0;-0}"
            });
            BenchmarkRows.Add(new BenchmarkRow
            {
                Metric = "Время формирования, с",
                Baseline = $"{mA.ElapsedSeconds:F3}",
                Developed = $"{mB.ElapsedSeconds:F3}",
                Change = $"{mB.ElapsedSeconds - mA.ElapsedSeconds:+0.000;-0.000}"
            });
        });
    }

    // ---------- Обновление представления ----------
    private void RefreshAll()
    {
        RefreshMetrics();
        RefreshRows();
        RefreshDayOptions();
        BuildGraph();
    }

    private void RefreshMetrics()
    {
        if (_result is null || _horizon is null) return;
        var m = ScheduleQuality.Calculate(_result, _doctors, _horizon, _lastElapsed);
        PlacedCard = $"{m.PlacedCount} / {_result.Requests.Count}";
        LoadCard = $"{m.AverageLoad:F1} %";
        EmptyCard = m.EmptySlots.ToString();
        GapsCard = m.Gaps.ToString();
        PrefCard = $"{m.PreferenceShare:F1} %";
        WaitCard = m.WaitingCount.ToString();
        TimeText = $"Время формирования: {_lastElapsed.TotalSeconds:F2} с";
    }

    private void RefreshRows()
    {
        Rows.Clear();
        DoctorRows.Clear();
        RequestRows.Clear();
        WaitingRows.Clear();
        if (_result is null) return;

        var names = _doctors.ToDictionary(d => d.Id);
        foreach (var a in _result.Appointments.OrderBy(a => a.SlotStart))
        {
            if (!names.TryGetValue(a.DoctorId, out var d)) continue;
            var r = _requests.FirstOrDefault(x => x.Id == a.RequestId);
            Rows.Add(new AppointmentRow
            {
                AppointmentId = a.Id,
                RequestId = a.RequestId,
                PatientName = PatientName(r?.PatientId ?? 0),
                DoctorName = d.FullName,
                Specialty = d.Specialty,
                StartText = a.SlotStart.ToString("dd.MM.yyyy HH:mm"),
                EndText = a.SlotEnd.ToString("HH:mm"),
                Cabinet = d.Cabinet,
                IsConfirmed = a.IsConfirmed
            });
        }

        foreach (var d in _doctors)
        {
            DoctorRows.Add(new DoctorRow
            {
                FullName = d.FullName,
                Specialty = d.Specialty,
                DurationText = $"{d.AppointmentDuration} мин",
                ShiftText = $"{d.ShiftStart:hh\\:mm}–{d.ShiftEnd:hh\\:mm}",
                LunchText = $"{d.LunchStart:hh\\:mm}–{d.LunchEnd:hh\\:mm}",
                Cabinet = d.Cabinet
            });
        }

        foreach (var r in _requests.OrderBy(r => r.Id))
        {
            RequestRows.Add(new RequestRow
            {
                Id = r.Id,
                PatientName = PatientName(r.PatientId),
                Specialty = r.RequiredSpecialty,
                GroupText = GroupText(r.PriorityGroup),
                PreferencesText = PreferencesText(r),
                StatusText = StatusText(r.Status)
            });
        }

        foreach (var r in _result.Waiting)
        {
            WaitingRows.Add(new WaitingRow
            {
                RequestId = r.Id,
                PatientName = PatientName(r.PatientId),
                Specialty = r.RequiredSpecialty,
                GroupText = GroupText(r.PriorityGroup),
                PreferencesText = PreferencesText(r)
            });
        }
    }

    private void RefreshDayOptions()
    {
        DayOptions.Clear();
        if (_horizon is null) return;
        var culture = new System.Globalization.CultureInfo("ru-RU");
        foreach (var day in _horizon.WorkingDays())
        {
            var text = day.ToString("ddd, dd.MM", culture);
            DayOptions.Add(new DayOption { Date = day, Text = char.ToUpper(text[0]) + text[1..] });
        }
        var keep = SelectedDay?.Date;
        SelectedDay = DayOptions.FirstOrDefault(d => d.Date == keep) ?? DayOptions.FirstOrDefault();
    }

    private void BuildGraph()
    {
        Columns.Clear();
        HourMarks.Clear();
        if (_horizon is null || _doctors.Count == 0 || SelectedDay is null) { GraphHeight = 0; return; }

        var day = SelectedDay.Date;
        var minStart = _doctors.Min(d => d.ShiftStart);
        var maxEnd = _doctors.Max(d => d.ShiftEnd);
        double height = (maxEnd - minStart).TotalMinutes * PxPerMinute;
        GraphHeight = height;

        for (var t = new TimeSpan((int)Math.Ceiling(minStart.TotalHours), 0, 0); t <= maxEnd; t += TimeSpan.FromHours(1))
            HourMarks.Add(new HourMark { Top = (t - minStart).TotalMinutes * PxPerMinute, Text = $"{t.Hours:D2}:00" });

        var appointments = _result?.Appointments
            .Where(a => a.SlotStart.Date == day)
            .ToDictionary(a => (a.DoctorId, a.SlotStart))
            ?? new Dictionary<(int, DateTime), Appointment>();

        foreach (var d in _doctors)
        {
            var blocks = new List<GraphBlock>
            {
                new()
                {
                    Top = (d.LunchStart - minStart).TotalMinutes * PxPerMinute,
                    Height = (d.LunchEnd - d.LunchStart).TotalMinutes * PxPerMinute,
                    Fill = LunchFill,
                    Foreground = MutedText,
                    Text = "Обед",
                    Detail = $"Обеденный перерыв: {d.LunchStart:hh\\:mm}–{d.LunchEnd:hh\\:mm}"
                }
            };

            foreach (var slot in d.GetDayGrid(day))
            {
                double top = (slot.Start.TimeOfDay - minStart).TotalMinutes * PxPerMinute;
                double h = slot.Duration * PxPerMinute;

                if (appointments.TryGetValue((d.Id, slot.Start), out var a))
                {
                    var r = _requests.FirstOrDefault(x => x.Id == a.RequestId);
                    blocks.Add(new GraphBlock
                    {
                        Top = top,
                        Height = h,
                        Fill = a.IsConfirmed ? ConfirmedFill : FlexibleFill,
                        Foreground = WhiteText,
                        Text = $"{slot.Start:HH:mm} · №{a.RequestId}",
                        Detail = $"Заявка №{a.RequestId}\nПациент: {PatientName(r?.PatientId ?? 0)}\n" +
                                 $"Врач: {d.FullName}\nВремя: {a.SlotStart:dd.MM.yyyy HH:mm}–{a.SlotEnd:HH:mm}\n" +
                                 $"Кабинет: {d.Cabinet}\n{(a.IsConfirmed ? "Подтверждена (зафиксирована)" : "Гибкое время")}"
                    });
                }
                else
                {
                    blocks.Add(new GraphBlock
                    {
                        Top = top,
                        Height = h,
                        Fill = FreeFill,
                        Stroke = FreeStroke,
                        Foreground = MutedText,
                        FontSize = 10,
                        Text = $"{slot.Start:HH:mm}",
                        Detail = $"Свободный слот {slot.Start:HH:mm}–{slot.End:HH:mm}"
                    });
                }
            }

            Columns.Add(new DoctorColumn
            {
                Title = d.FullName,
                Subtitle = $"{d.Specialty} · каб. {d.Cabinet}",
                Height = height,
                Blocks = blocks.OrderBy(b => b.Top).ToList()
            });
        }
    }

    // ---------- Вспомогательные ----------
    private string PatientName(int patientId) =>
        _patients.FirstOrDefault(p => p.Id == patientId)?.FullName ?? $"Пациент {patientId}";

    private string DoctorName(int? doctorId) =>
        doctorId.HasValue ? _doctors.FirstOrDefault(d => d.Id == doctorId.Value)?.FullName ?? $"врач №{doctorId}" : "";

    private static string GroupText(PriorityGroup g) => g switch
    {
        PriorityGroup.ExactDoctorAndTime => "1 · врач и время",
        PriorityGroup.DoctorOrPeriod => "2 · врач / период",
        _ => "3 · без предпочтений"
    };

    private static string StatusText(RequestStatus s) => s switch
    {
        RequestStatus.New => "Новая",
        RequestStatus.Placed => "Размещена",
        RequestStatus.Waiting => "Лист ожидания",
        _ => "Отменена"
    };

    private string PreferencesText(Request r)
    {
        var parts = new List<string>();
        if (r.PreferredDoctorId.HasValue) parts.Add(DoctorName(r.PreferredDoctorId));
        if (r.PreferredDate.HasValue) parts.Add(r.PreferredDate.Value.ToString("dd.MM.yyyy"));
        if (r.PreferredTime.HasValue) parts.Add(r.PreferredTime.Value.ToString(@"hh\:mm"));
        if (r.PreferredPeriod.HasValue) parts.Add(PeriodText(r.PreferredPeriod.Value));
        return parts.Count > 0 ? string.Join(", ", parts) : "—";
    }

    private static string PeriodText(DayPeriod p) => p switch
    {
        DayPeriod.Morning => "утро",
        DayPeriod.Afternoon => "день",
        _ => "вечер"
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}