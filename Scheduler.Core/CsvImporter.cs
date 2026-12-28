using System.Globalization;

namespace Scheduler.Core;

public static class CsvImporter
{
    public static char DetectSeparator(string header)
    {
        char[] candidates = { ';', ',', '\t' };
        return candidates.OrderByDescending(c => header.Count(ch => ch == c)).First();
    }

    public static List<Doctor> ImportDoctors(string path)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) return new();
        char sep = DetectSeparator(lines[0]);
        var list = new List<Doctor>();

        int lineNo = 1;
        foreach (var line in lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            lineNo++;
            try
            {
                var f = line.Split(sep);
                if (f.Length < 8)
                    throw new InvalidDataException("ожидается 8 полей: ФИО;Специальность;Длительность;НачалоСмены;КонецСмены;НачалоОбеда;КонецОбеда;Кабинет.");
                list.Add(new Doctor
                {
                    FullName = f[0].Trim(),
                    Specialty = f[1].Trim(),
                    AppointmentDuration = int.Parse(f[2]),
                    ShiftStart = TimeSpan.Parse(f[3], CultureInfo.InvariantCulture),
                    ShiftEnd = TimeSpan.Parse(f[4], CultureInfo.InvariantCulture),
                    LunchStart = TimeSpan.Parse(f[5], CultureInfo.InvariantCulture),
                    LunchEnd = TimeSpan.Parse(f[6], CultureInfo.InvariantCulture),
                    Cabinet = f[7].Trim()
                });
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidDataException)
            {
                throw new InvalidDataException($"Строка {lineNo}: {ex.Message}");
            }
        }
        return list;
    }

    public static List<Request> ImportRequests(string path, IReadOnlyList<Service> services)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) return new();
        char sep = DetectSeparator(lines[0]);
        var list = new List<Request>();

        int lineNo = 1;
        foreach (var line in lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            lineNo++;
            try
            {
                var f = line.Split(sep);
                if (f.Length < 6)
                    throw new InvalidDataException("ожидается 6 полей: Пациент;Услуга;Врач;Дата;Время;Период.");
                int serviceId = int.Parse(f[1]);
                var svc = services.FirstOrDefault(s => s.Id == serviceId)
                    ?? throw new InvalidDataException($"услуга с кодом {serviceId} не найдена в справочнике.");
                var r = new Request
                {
                    PatientId = int.Parse(f[0]),
                    ServiceId = svc.Id,
                    RequiredSpecialty = svc.Specialty,
                    PreferredDoctorId = NInt(f[2]),
                    PreferredDate = NDate(f[3]),
                    PreferredTime = NTime(f[4]),
                    PreferredPeriod = NPeriod(f[5]),
                    Status = RequestStatus.New
                };
                r.PriorityGroup = Classify(r);
                list.Add(r);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidDataException)
            {
                throw new InvalidDataException($"Строка {lineNo}: {ex.Message}");
            }
        }
        return list;
    }

    public static PriorityGroup Classify(Request r)
    {
        if (r.PreferredDoctorId.HasValue && r.PreferredDate.HasValue && r.PreferredTime.HasValue)
            return PriorityGroup.ExactDoctorAndTime;
        if (r.PreferredDoctorId.HasValue || r.PreferredDate.HasValue || r.PreferredPeriod.HasValue)
            return PriorityGroup.DoctorOrPeriod;
        return PriorityGroup.NoPreference;
    }

    private static int? NInt(string s) => int.TryParse(s.Trim(), out var v) ? v : null;
    private static DateTime? NDate(string s) =>
        DateTime.TryParse(s.Trim(), CultureInfo.GetCultureInfo("ru-RU"), DateTimeStyles.None, out var v) ? v.Date : null;
    private static TimeSpan? NTime(string s) => TimeSpan.TryParse(s.Trim(), out var v) ? v : null;
    private static DayPeriod? NPeriod(string s) => Enum.TryParse<DayPeriod>(s.Trim(), true, out var v) ? v : null;
}