namespace Scheduler.Core;

public class User
{
    public int Id { get; set; }
    public string Login { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
}

public class Doctor
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public string FullName { get; set; } = "";
    public string Specialty { get; set; } = "";
    public int AppointmentDuration { get; set; }      // D_j
    public TimeSpan ShiftStart { get; set; }
    public TimeSpan ShiftEnd { get; set; }
    public TimeSpan LunchStart { get; set; }
    public TimeSpan LunchEnd { get; set; }
    public string Cabinet { get; set; } = "";

    public double ShiftMinutes => (ShiftEnd - ShiftStart).TotalMinutes;
    public double LunchMinutes => (LunchEnd - LunchStart).TotalMinutes;

    /// T_j за день: floor((смена − обед) / D_j).
    public int SlotsPerDay => (int)Math.Floor((ShiftMinutes - LunchMinutes) / AppointmentDuration);

    /// Сетка строится независимо в двух интервалах, разделённых обедом.
    public IEnumerable<Slot> GetDayGrid(DateTime day)
    {
        var segments = new[]
        {
            (From: day + ShiftStart, To: day + LunchStart),
            (From: day + LunchEnd,   To: day + ShiftEnd)
        };
        foreach (var (from, to) in segments)
            for (var t = from; t.AddMinutes(AppointmentDuration) <= to; t = t.AddMinutes(AppointmentDuration))
                yield return new Slot(t, AppointmentDuration);
    }

    public IEnumerable<Slot> GetFreeSlots(PlanningHorizon h) =>
        h.WorkingDays().SelectMany(GetDayGrid).Where(s => !h.IsOccupied(Id, s.Start));
}

public class Patient
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
}

public class Service
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Specialty { get; set; } = "";
    public int NormDuration { get; set; }
}

public class Request
{
    public int Id { get; set; }
    public int PatientId { get; set; }
    public int ServiceId { get; set; }
    public int? PreferredDoctorId { get; set; }
    public DateTime? PreferredDate { get; set; }
    public TimeSpan? PreferredTime { get; set; }
    public DayPeriod? PreferredPeriod { get; set; }
    public PriorityGroup PriorityGroup { get; set; }
    public RequestStatus Status { get; set; }
    public string RequiredSpecialty { get; set; } = "";
}

public class Appointment
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int DoctorId { get; set; }
    public DateTime SlotStart { get; set; }
    public DateTime SlotEnd { get; set; }
    public bool IsConfirmed { get; set; }
    public bool IsActive { get; set; } = true;
}

public class WaitingListItem
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public DateTime CreatedAt { get; set; }
}