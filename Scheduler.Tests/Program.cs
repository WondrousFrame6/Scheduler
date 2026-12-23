using System.Diagnostics;
using Scheduler.Core;
using Scheduler.Data;

var monday = new DateTime(2026, 12, 7);
var mode = args.Length > 0 ? args[0] : "tests";

if (mode == "seed") { RunSeed(); return; }
if (mode == "tests") RunTests(monday);
else RunBenchmark(monday);

static (List<Doctor> Doctors, List<Request> Requests) Load(DateTime monday)
{
    using var db = new ScheduleContext("schedule.db");
    DbSeeder.Seed(db, monday);
    return (db.Doctors.ToList(), db.Requests.ToList());
}

static void RunTests(DateTime monday)
{
    Console.WriteLine("| № | Сценарий | Ожидаемый результат | Фактический результат | Статус |");
    int n = 0;
    void Row(string scenario, string expected, bool ok)
    {
        n++;
        Console.WriteLine($"| {n} | {scenario} | {expected} | {(ok ? "Соответствует" : "НЕ соответствует")} | {(ok ? "Пройден" : "Провален")} |");
    }

    // 1. Штатный набор
    {
        var (docs, reqs) = Load(monday);
        var h = new PlanningHorizon(monday, 5);
        var res = new Scheduler.Core.Scheduler(h, docs, new WeightOptions()).Build(reqs);
        bool noOverlap = res.Appointments.GroupBy(a => (a.DoctorId, a.SlotStart)).All(g => g.Count() == 1);
        bool onePerRequest = res.Appointments.GroupBy(a => a.RequestId).All(g => g.Count() == 1);
        Row("Штатный набор: 4 врача, 300 заявок", "Жёсткие ограничения соблюдены", noOverlap && onePerRequest);
    }
    // 2. Пустой набор заявок
    {
        var (docs, _) = Load(monday);
        var v = InputValidator.Validate(docs, new List<Request>());
        Row("Пустой набор заявок", "Отказ с сообщением", !v.IsValid);
    }
    // 3. Нет врачей
    {
        var (_, reqs) = Load(monday);
        var v = InputValidator.Validate(new List<Doctor>(), reqs);
        Row("Отсутствуют сведения о врачах", "Отказ с причиной", !v.IsValid);
    }
    // 4. Пересечение смены и обеда
    {
        var (docs, reqs) = Load(monday);
        docs[0].LunchStart = new TimeSpan(8, 0, 0);
        var v = InputValidator.Validate(docs, reqs);
        Row("Пересечение границ смены и обеда", "Запись врача отклонена", !v.IsValid);
    }
    // 5. Специальность без врача
    {
        var (docs, reqs) = Load(monday);
        reqs[0].RequiredSpecialty = "Офтальмолог";
        InputValidator.Validate(docs, reqs);
        var h = new PlanningHorizon(monday, 5);
        var res = new Scheduler.Core.Scheduler(h, docs, new WeightOptions()).Build(reqs);
        Row("Заявка на специальность без врача", "Лист ожидания", res.Waiting.Any(r => r.RequiredSpecialty == "Офтальмолог"));
    }
    // 6. Две заявки первой группы на один интервал
    {
        var (docs, _) = Load(monday);
        var d = docs[0];
        var slot = d.GetDayGrid(monday).First();
        var two = Enumerable.Range(1, 2).Select(i => new Request
        {
            Id = i,
            PatientId = i,
            ServiceId = 1,
            RequiredSpecialty = d.Specialty,
            PriorityGroup = PriorityGroup.ExactDoctorAndTime,
            Status = RequestStatus.New,
            PreferredDoctorId = d.Id,
            PreferredDate = slot.Start.Date,
            PreferredTime = slot.Start.TimeOfDay
        }).ToList();
        var h = new PlanningHorizon(monday, 5);
        var res = new Scheduler.Core.Scheduler(h, docs, new WeightOptions()).Build(two);
        Row("Две заявки первой группы на один интервал", "Одна размещена, вторая в листе",
            res.Appointments.Count == 1 && res.Waiting.Count == 1);
    }
    // 7. Массовая отмена
    {
        var (docs, reqs) = Load(monday);
        var h = new PlanningHorizon(monday, 5);
        var sch = new Scheduler.Core.Scheduler(h, docs, new WeightOptions());
        var res = sch.Build(reqs);
        var cancel = res.Appointments.Take(30).ToList();
        foreach (var a in cancel)
        {
            var doc = docs.First(x => x.Id == a.DoctorId);
            h.Release(doc.Id, doc.Cabinet, a.SlotStart);
            res.Appointments.Remove(a);
            var r = reqs.First(x => x.Id == a.RequestId);
            r.Status = RequestStatus.New;
        }
        int before = res.Appointments.Count;
        var again = sch.Build(reqs);
        Row("Массовая отмена 30 записей", "Слоты предложены повторно", again.Appointments.Count > 0 && before + again.Appointments.Count <= 300);
    }
    // 8. Локальный поиск не двигает зафиксированные
    {
        var (docs, reqs) = Load(monday);
        var h = new PlanningHorizon(monday, 5);
        var res = new Scheduler.Core.Scheduler(h, docs, new WeightOptions()).Build(reqs);
        var fixedOnes = res.Appointments.Where(a => a.IsConfirmed).ToList();
        bool intact = fixedOnes.All(a => reqs.First(r => r.Id == a.RequestId).PreferredTime == a.SlotStart.TimeOfDay);
        Row("Локальный поиск при зафиксированных записях", "Записи не перемещены", intact);
    }
    // 9. Услуга длиннее остатка смены
    {
        var (docs, _) = Load(monday);
        var d = docs[0];
        var last = d.GetDayGrid(monday).Last();
        var r = new Request
        {
            Id = 1,
            PatientId = 1,
            ServiceId = 1,
            RequiredSpecialty = d.Specialty,
            PriorityGroup = PriorityGroup.ExactDoctorAndTime,
            Status = RequestStatus.New,
            PreferredDoctorId = d.Id,
            PreferredDate = last.Start.Date,
            PreferredTime = last.Start.AddMinutes(5).TimeOfDay
        };
        var h = new PlanningHorizon(monday, 5);
        var res = new Scheduler.Core.Scheduler(h, docs, new WeightOptions()).Build(new List<Request> { r });
        Row("Длительность услуги превышает остаток смены", "Лист ожидания", res.Waiting.Count == 1);
    }
}

static void RunBenchmark(DateTime monday)
{
    var (docsA, reqsA) = Load(monday);
    var hA = new PlanningHorizon(monday, 5);
    var swA = Stopwatch.StartNew();
    var baseRes = BaselineScheduler.Build(reqsA, docsA, hA);
    swA.Stop();
    var mA = ScheduleQuality.Calculate(baseRes, docsA, hA, swA.Elapsed);

    var (docsB, reqsB) = Load(monday);
    var hB = new PlanningHorizon(monday, 5);
    var swB = Stopwatch.StartNew();
    var ourRes = new Scheduler.Core.Scheduler(hB, docsB, new WeightOptions()).Build(reqsB);
    swB.Stop();
    var mB = ScheduleQuality.Calculate(ourRes, docsB, hB, swB.Elapsed);

    Console.WriteLine($"T = {docsB.Sum(d => d.SlotsPerDay * 5)}; заявок = {reqsB.Count}");
    Console.WriteLine($"Группы: 1 — {reqsB.Count(r => r.PriorityGroup == PriorityGroup.ExactDoctorAndTime)}, " +
                      $"2 — {reqsB.Count(r => r.PriorityGroup == PriorityGroup.DoctorOrPeriod)}, " +
                      $"3 — {reqsB.Count(r => r.PriorityGroup == PriorityGroup.NoPreference)}");
    Console.WriteLine();
    Console.WriteLine("| Метрика | Базовый подход | Разработанный модуль | Изменение |");
    Console.WriteLine($"| Размещено заявок | {mA.PlacedCount} ({mA.PlacedShare:F1} %) | {mB.PlacedCount} ({mB.PlacedShare:F1} %) | {mB.PlacedShare - mA.PlacedShare:+0.0;-0.0} п. п. |");
    Console.WriteLine($"| Средняя загрузка | {mA.AverageLoad:F1} % | {mB.AverageLoad:F1} % | {mB.AverageLoad - mA.AverageLoad:+0.0;-0.0} п. п. |");
    Console.WriteLine($"| Незанятых слотов (G) | {mA.EmptySlots} | {mB.EmptySlots} | {mB.EmptySlots - mA.EmptySlots} |");
    Console.WriteLine($"| «Окон» | {mA.Gaps} | {mB.Gaps} | {(mA.Gaps == 0 ? 0 : 100.0 * (mB.Gaps - mA.Gaps) / mA.Gaps):F1} % |");
    Console.WriteLine($"| Удовлетворено предпочтений | {mA.PreferenceShare:F1} % | {mB.PreferenceShare:F1} % | {mB.PreferenceShare - mA.PreferenceShare:+0.0;-0.0} п. п. |");
    Console.WriteLine($"| Лист ожидания | {mA.WaitingCount} | {mB.WaitingCount} | {mB.WaitingCount - mA.WaitingCount} |");
    Console.WriteLine($"| Время, с | {mA.ElapsedSeconds:F2} | {mB.ElapsedSeconds:F2} | {mB.ElapsedSeconds - mA.ElapsedSeconds:+0.00;-0.00} |");

    int substituted = ourRes.Appointments.Count(a =>
    {
        var r = reqsB.First(x => x.Id == a.RequestId);
        return r.PreferredDoctorId.HasValue && r.PreferredDoctorId.Value != a.DoctorId;
    });
    Console.WriteLine($"Размещено у другого врача той же специальности: {substituted}");

    Console.WriteLine("Лист ожидания по группам: " +
        string.Join(", ", ourRes.Waiting
            .GroupBy(r => r.PriorityGroup)
            .OrderBy(g => g.Key)
            .Select(g => $"группа {(int)g.Key} — {g.Count()}")));
}

static void RunSeed()
{
    var currentDir = Directory.GetCurrentDirectory();

    if (currentDir.EndsWith("Scheduler.Tests", StringComparison.OrdinalIgnoreCase))
    {
        // Добавлено ?? currentDir на случай, если GetDirectoryName вернет null
        currentDir = Path.GetDirectoryName(currentDir) ?? currentDir;
    }

    var dbPath = Path.Combine(currentDir, "Scheduler.App", "schedule.db");

    Console.WriteLine($"Попытка создания базы данных по пути: {dbPath}");

    var targetFolder = Path.GetDirectoryName(dbPath);
    if (!Directory.Exists(targetFolder))
    {
        Console.WriteLine($"ОШИБКА: Папка '{targetFolder}' не найдена.");
        return;
    }

    try
    {
        using var db = new ScheduleContext(dbPath);
        DbSeeder.Seed(db, new DateTime(2026, 12, 7));

        Console.WriteLine("База данных успешно создана!");
        Console.WriteLine($"  Путь: {dbPath}");
        Console.WriteLine($"  Пользователей: {db.Users.Count()}");
        Console.WriteLine($"  Врачей: {db.Doctors.Count()}");
        Console.WriteLine($"  Заявок: {db.Requests.Count()}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Ошибка при создании БД: {ex.Message}");
    }
}