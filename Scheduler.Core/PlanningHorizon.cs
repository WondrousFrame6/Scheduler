namespace Scheduler.Core;

public sealed class PlanningHorizon
{
    private readonly HashSet<(int, DateTime)> _slots = new();
    private readonly HashSet<(string, DateTime)> _cabinets = new();

    public DateTime Start { get; }
    public int Days { get; }   // число рабочих дней

    public PlanningHorizon(DateTime start, int days) { Start = start.Date; Days = days; }

    public IEnumerable<DateTime> WorkingDays()
    {
        var day = Start;
        int taken = 0;
        while (taken < Days)
        {
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                yield return day;
                taken++;
            }
            day = day.AddDays(1);
        }
    }

    public bool IsOccupied(int doctorId, DateTime start) => _slots.Contains((doctorId, start));
    public bool IsCabinetOccupied(string cabinet, DateTime start) => _cabinets.Contains((cabinet, start));

    public void Occupy(int doctorId, string cabinet, DateTime start)
    {
        _slots.Add((doctorId, start));
        _cabinets.Add((cabinet, start));
    }

    public void Release(int doctorId, string cabinet, DateTime start)
    {
        _slots.Remove((doctorId, start));
        _cabinets.Remove((cabinet, start));
    }
}