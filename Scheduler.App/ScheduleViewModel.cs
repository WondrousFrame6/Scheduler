using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;
using Microsoft.Win32;
using Scheduler.Core;
using Scheduler.Data;

namespace Scheduler.App;

public sealed class AppointmentRow
{
    public int RequestId { get; init; }
    public string DoctorName { get; init; } = "";
    public string Specialty { get; init; } = "";
    public string StartText { get; init; } = "";
    public string EndText { get; init; } = "";
    public string Cabinet { get; init; } = "";
    public bool IsConfirmed { get; init; }
}

public sealed class ScheduleViewModel : INotifyPropertyChanged
{
    private readonly User _user;
    private List<Doctor> _doctors = new();
    private List<Request> _requests = new();
    private ScheduleResult? _result;
    public bool IsAdmin => _user.Role == UserRole.Administrator;
    private readonly string _dbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "schedule.db");

    public ObservableCollection<AppointmentRow> Rows { get; } = new();
    private string _userFullName = "";

    public string UserInfo => $"{(_user.Role == UserRole.Administrator ? "Администратор" : "Врач")}: {(_user.Role == UserRole.Administrator ? _user.Login : _userFullName)}"; public ICommand BuildCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand LogoutCommand { get; }

    private string _metricsText = "Расписание не сформировано.";
    public string MetricsText
    {
        get => _metricsText;
        private set { _metricsText = value; OnChanged(nameof(MetricsText)); }
    }

    private string _error = "";
    public string Error
    {
        get => _error;
        private set { _error = value; OnChanged(nameof(Error)); }
    }

    public ScheduleViewModel(User user)
    {
        _user = user;
        BuildCommand = new RelayCommand(Build);
        ExportCommand = new RelayCommand(Export);
        LogoutCommand = new RelayCommand(Logout);
        LoadFromDb();
    }

    private void LoadFromDb()
    {
        try
        {
            using var db = new ScheduleContext(_dbPath);
            db.Database.EnsureCreated();

            var allDoctors = db.Doctors.ToList();
            var allRequests = db.Requests.ToList();

            // Фильтрация для врача
            Doctor? myDoctor = null;
            if (_user.Role == UserRole.Doctor)
            {
                myDoctor = allDoctors.FirstOrDefault(d => d.UserId == _user.Id);
                if (myDoctor != null)
                {
                    _doctors = new List<Doctor> { myDoctor };
                    _requests = allRequests.Where(r => r.RequiredSpecialty == myDoctor.Specialty).ToList();
                }
                else
                {
                    _doctors = new List<Doctor>();
                    _requests = new List<Request>();
                }
            }
            else
            {
                _doctors = allDoctors;
                _requests = allRequests;
            }
            // Загрузка полного имени пользователя
            if (_user.Role == UserRole.Doctor && myDoctor != null)
            {
                _userFullName = myDoctor.FullName;
            }
            else
            {
                _userFullName = _user.Login;
            }
            OnChanged(nameof(UserInfo));
            // Чтение сохранённого расписания
            var appointments = db.Appointments
                .Where(a => a.IsActive)
                .ToList();

            if (myDoctor != null)
                appointments = appointments.Where(a => a.DoctorId == myDoctor.Id).ToList();

            if (appointments.Count > 0)
            {
                _result = new ScheduleResult { Requests = _requests };
                foreach (var a in appointments)
                    _result.Appointments.Add(a);

                var horizon = new PlanningHorizon(new DateTime(2026, 12, 7), 5);
                var m = ScheduleQuality.Calculate(_result, _doctors, horizon, TimeSpan.Zero);
                MetricsText = FormatMetrics(m, _requests.Count);

                Rows.Clear();
                var names = _doctors.ToDictionary(d => d.Id);
                foreach (var a in _result.Appointments.OrderBy(a => a.SlotStart))
                {
                    if (names.TryGetValue(a.DoctorId, out var d))
                    {
                        Rows.Add(new AppointmentRow
                        {
                            RequestId = a.RequestId,
                            DoctorName = d.FullName,
                            Specialty = d.Specialty,
                            StartText = a.SlotStart.ToString("dd.MM.yyyy HH:mm"),
                            EndText = a.SlotEnd.ToString("HH:mm"),
                            Cabinet = d.Cabinet,
                            IsConfirmed = a.IsConfirmed
                        });
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Error = $"Ошибка загрузки: {ex.Message}";
        }
    }

    private void Build()
    {
        Error = "";

        foreach (var r in _requests) r.Status = RequestStatus.New;

        var v = InputValidator.Validate(_doctors, _requests);
        if (!v.IsValid) { Error = v.Message; return; }

        var horizon = new PlanningHorizon(new DateTime(2026, 12, 7), 5);
        var scheduler = new Core.Scheduler(horizon, _doctors, new WeightOptions());

        var sw = Stopwatch.StartNew();
        _result = scheduler.Build(_requests);
        sw.Stop();

        SaveToDb(_result);

        var m = ScheduleQuality.Calculate(_result, _doctors, horizon, sw.Elapsed);
        MetricsText = FormatMetrics(m, _requests.Count);

        Rows.Clear();
        var names = _doctors.ToDictionary(d => d.Id);
        foreach (var a in _result.Appointments.OrderBy(a => a.SlotStart))
        {
            var d = names[a.DoctorId];
            Rows.Add(new AppointmentRow
            {
                RequestId = a.RequestId,
                DoctorName = d.FullName,
                Specialty = d.Specialty,
                StartText = a.SlotStart.ToString("dd.MM.yyyy HH:mm"),
                EndText = a.SlotEnd.ToString("HH:mm"),
                Cabinet = d.Cabinet,
                IsConfirmed = a.IsConfirmed
            });
        }
    }

    private void SaveToDb(ScheduleResult result)
    {
        try
        {
            using var db = new ScheduleContext(_dbPath);
            db.Database.EnsureCreated();

            var oldAppointments = db.Appointments.Where(a => a.IsActive).ToList();
            foreach (var a in oldAppointments) a.IsActive = false;

            foreach (var a in result.Appointments)
                db.Appointments.Add(a);

            db.SaveChanges();
        }
        catch (Exception ex)
        {
            Error = $"Ошибка сохранения: {ex.Message}";
        }
    }

    private string FormatMetrics(ScheduleMetrics m, int totalRequests)
    {
        return $"Размещено: {m.PlacedCount} из {totalRequests} ({m.PlacedShare:F1} %)   |   " +
               $"Загрузка врачей: {m.AverageLoad:F1} %   |   Незанятых слотов (G): {m.EmptySlots}   |   " +
               $"«Окон»: {m.Gaps}   |   Предпочтения соблюдены: {m.PreferenceShare:F1} %   |   " +
               $"Лист ожидания: {m.WaitingCount}   |   Время: {m.ElapsedSeconds:F2} с";
    }

    private void Export()
    {
        if (_result is null) { Error = "Сначала сформируйте расписание."; return; }
        var dlg = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "schedule.csv" };
        if (dlg.ShowDialog() == true) ScheduleExporter.ToCsv(dlg.FileName, _result, _doctors);
    }

    private void Logout()
    {
        LogoutRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? LogoutRequested;

    public void ImportDoctors(string path)
    {
        _doctors = CsvImporter.ImportDoctors(path);
        Error = $"Загружено врачей: {_doctors.Count}";
    }

    public void ImportRequests(string path)
    {
        using var db = new ScheduleContext(_dbPath);
        _requests = CsvImporter.ImportRequests(path, db.Services.ToList());
        Error = $"Загружено заявок: {_requests.Count}";
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}