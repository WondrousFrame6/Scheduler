using System.Text;

namespace Scheduler.Core;

public static class ScheduleExporter
{
    public static void ToCsv(string path, ScheduleResult result, IReadOnlyList<Doctor> doctors)
    {
        var names = doctors.ToDictionary(d => d.Id, d => d.FullName);
        var lines = new List<string> { "Заявка;Врач;Начало;Окончание;Подтверждена" };

        lines.AddRange(result.Appointments
            .OrderBy(a => a.SlotStart)
            .Select(a => string.Join(';',
                a.RequestId, names[a.DoctorId],
                a.SlotStart.ToString("dd.MM.yyyy HH:mm"),
                a.SlotEnd.ToString("HH:mm"),
                a.IsConfirmed ? "да" : "нет")));

        lines.Add("");
        lines.Add("Лист ожидания");
        lines.AddRange(result.Waiting.Select(r => r.Id.ToString()));

        File.WriteAllLines(path, lines, Encoding.UTF8);
    }
}