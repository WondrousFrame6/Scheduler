namespace Scheduler.Core;

public sealed class ScheduleMetrics
{
    public int PlacedCount { get; init; }
    public int WaitingCount { get; init; }
    public int EmptySlots { get; init; }          // G
    public int Gaps { get; init; }                // «окна»
    public double PlacedShare { get; init; }
    public double AverageLoad { get; init; }
    public double PreferenceShare { get; init; }
    public double ElapsedSeconds { get; init; }
}

public static class ScheduleQuality
{
    /// «Окно» — незанятый слот, у которого оба соседа в той же смене заняты.
    public static int CountGaps(ScheduleResult result, IReadOnlyList<Doctor> doctors, PlanningHorizon h)
    {
        int gaps = 0;
        foreach (var d in doctors)
        {
            var occupied = new HashSet<DateTime>(
                result.Appointments.Where(a => a.DoctorId == d.Id).Select(a => a.SlotStart));

            foreach (var day in h.WorkingDays())
            {
                var grid = d.GetDayGrid(day).Select(s => s.Start).ToList();
                for (int i = 1; i < grid.Count - 1; i++)
                    if (!occupied.Contains(grid[i]) && occupied.Contains(grid[i - 1]) && occupied.Contains(grid[i + 1]))
                        gaps++;
            }
        }
        return gaps;
    }

    public static ScheduleMetrics Calculate(ScheduleResult result, IReadOnlyList<Doctor> doctors,
                                            PlanningHorizon h, TimeSpan elapsed)
    {
        int days = h.WorkingDays().Count();
        int totalSlots = doctors.Sum(d => d.SlotsPerDay * days);
        int used = result.Appointments.Count;
        int requests = result.Requests.Count;
        var byId = result.Requests.ToDictionary(r => r.Id);

        // Знаменатель: заявки, у которых есть хотя бы одно предпочтение
        // (желаемый врач ИЛИ желаемый период)
        int withPref = result.Requests.Count(r =>
            r.PreferredDoctorId.HasValue || r.PreferredPeriod.HasValue);

        // Числитель: заявки, у которых И врач совпал, И период совпал
        // (если предпочтение не задано — оно считается автоматически удовлетворённым)
        int satisfied = result.Appointments.Count(a =>
        {
            var r = byId[a.RequestId];
            bool doctorOk = !r.PreferredDoctorId.HasValue || r.PreferredDoctorId == a.DoctorId;
            bool periodOk = !r.PreferredPeriod.HasValue || InPeriod(a.SlotStart, r.PreferredPeriod.Value);
            return doctorOk && periodOk;
        });

        return new ScheduleMetrics
        {
            PlacedCount = used,
            WaitingCount = result.Waiting.Count,
            EmptySlots = totalSlots - used,
            Gaps = CountGaps(result, doctors, h),
            PlacedShare = requests == 0 ? 0 : 100.0 * used / requests,
            AverageLoad = totalSlots == 0 ? 0 : 100.0 * used / totalSlots,
            PreferenceShare = withPref == 0 ? 0 : 100.0 * satisfied / withPref,
            ElapsedSeconds = elapsed.TotalSeconds
        };
    }

    private static bool InPeriod(DateTime t, DayPeriod p) => p switch
    {
        DayPeriod.Morning => t.Hour < 12,
        DayPeriod.Afternoon => t.Hour >= 12 && t.Hour < 16,
        _ => t.Hour >= 16
    };
}