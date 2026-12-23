namespace Scheduler.Core;

public readonly struct Slot
{
    public DateTime Start { get; }
    public int Duration { get; }
    public DateTime End => Start.AddMinutes(Duration);

    public Slot(DateTime start, int duration) { Start = start; Duration = duration; }

    public bool WithinShift(Doctor d) =>
        Start.TimeOfDay >= d.ShiftStart && End.TimeOfDay <= d.ShiftEnd;

    public bool OverlapsLunch(Doctor d) =>
        Start.TimeOfDay < d.LunchEnd && d.LunchStart < End.TimeOfDay;
}