namespace Scheduler.Core;

public sealed class ScheduleResult
{
    public List<Appointment> Appointments { get; } = new();
    public List<Request> Waiting { get; } = new();
    public IReadOnlyList<Request> Requests { get; init; } = Array.Empty<Request>();
}

public sealed class Scheduler
{
    private const int LocalSearchPasses = 3;

    private readonly PlanningHorizon _horizon;
    private readonly IReadOnlyList<Doctor> _doctors;
    private readonly WeightOptions _weights;

    public Scheduler(PlanningHorizon horizon, IReadOnlyList<Doctor> doctors, WeightOptions weights)
    {
        _horizon = horizon; _doctors = doctors; _weights = weights;
    }

    public ScheduleResult Build(IReadOnlyList<Request> requests)
    {
        var result = new ScheduleResult { Requests = requests };

        var ordered = requests
            .Where(r => r.Status == RequestStatus.New)
            .OrderBy(r => (int)r.PriorityGroup)
            .ThenBy(r => r.Id)
            .ToList();

        foreach (var request in ordered)
        {
            if (Place(request, result)) continue;
            request.Status = RequestStatus.Waiting;
            result.Waiting.Add(request);
        }

        ImproveByLocalSearch(result);
        return result;
    }

    private bool Place(Request request, ScheduleResult result)
    {
        // Первая группа: только указанный врач и указанный интервал.
        // Альтернативный врач не подбирается.
        var candidates = request.PriorityGroup == PriorityGroup.ExactDoctorAndTime
            ? _doctors.Where(d => d.Id == request.PreferredDoctorId)
            : PreferredFirst(request);

        foreach (var doctor in candidates)
        {
            if (!TryPlace(request, doctor, out var slot)) continue;
            Commit(request, doctor, slot, result);
            return true;
        }
        return false;
    }

    private IEnumerable<Doctor> PreferredFirst(Request r) =>
        _doctors.Where(d => d.Specialty == r.RequiredSpecialty)
                .OrderByDescending(d => d.Id == r.PreferredDoctorId);

    private bool TryPlace(Request request, Doctor doctor, out Slot assigned)
    {
        assigned = default;
        if (request.RequiredSpecialty != doctor.Specialty) return false;

        foreach (var slot in doctor.GetFreeSlots(_horizon))
        {
            if (slot.Duration < doctor.AppointmentDuration) continue;
            if (slot.OverlapsLunch(doctor)) continue;
            if (!slot.WithinShift(doctor)) continue;
            if (!IsRoomAvailable(doctor, slot)) continue;
            if (!MatchesPreference(request, doctor, slot)) continue;
            assigned = slot;
            return true;
        }
        return false;
    }

    private bool IsRoomAvailable(Doctor d, Slot s) => !_horizon.IsCabinetOccupied(d.Cabinet, s.Start);

    private static bool MatchesPreference(Request r, Doctor d, Slot s)
    {
        switch (r.PriorityGroup)
        {
            case PriorityGroup.ExactDoctorAndTime:
                return d.Id == r.PreferredDoctorId
                    && r.PreferredDate.HasValue && r.PreferredTime.HasValue
                    && s.Start.Date == r.PreferredDate.Value.Date
                    && s.Start.TimeOfDay == r.PreferredTime.Value;

            case PriorityGroup.DoctorOrPeriod:
                // Врач — мягкое предпочтение; дата и период соблюдаются.
                if (r.PreferredDate.HasValue && s.Start.Date != r.PreferredDate.Value.Date) return false;
                if (r.PreferredPeriod.HasValue && !InPeriod(s.Start, r.PreferredPeriod.Value)) return false;
                return true;

            default:
                return true;
        }
    }

    private static bool InPeriod(DateTime t, DayPeriod p) => p switch
    {
        DayPeriod.Morning   => t.Hour < 12,
        DayPeriod.Afternoon => t.Hour >= 12 && t.Hour < 16,
        _                   => t.Hour >= 16
    };

    private void Commit(Request r, Doctor d, Slot s, ScheduleResult result)
    {
        result.Appointments.Add(new Appointment
        {
            RequestId = r.Id,
            DoctorId = d.Id,
            SlotStart = s.Start,
            SlotEnd = s.End,
            IsConfirmed = r.PriorityGroup == PriorityGroup.ExactDoctorAndTime,
            IsActive = true
        });
        r.Status = RequestStatus.Placed;
        _horizon.Occupy(d.Id, d.Cabinet, s.Start);
    }

    /// Отмена записи администратором: слот освобождается, заявка получает статус «Отменена».
    public bool Cancel(ScheduleResult result, Appointment appointment)
    {
        if (!appointment.IsActive || !result.Appointments.Contains(appointment)) return false;
        var doctor = _doctors.FirstOrDefault(d => d.Id == appointment.DoctorId);
        if (doctor is null) return false;

        _horizon.Release(doctor.Id, doctor.Cabinet, appointment.SlotStart);
        appointment.IsActive = false;
        result.Appointments.Remove(appointment);

        var request = result.Requests.FirstOrDefault(r => r.Id == appointment.RequestId);
        if (request != null) request.Status = RequestStatus.Cancelled;
        return true;
    }

    /// Повторное размещение заявок из листа ожидания по событию отмены записи (этап 4 методологии).
    public int ReofferWaiting(ScheduleResult result)
    {
        int placed = 0;
        var ordered = result.Waiting
            .OrderBy(r => (int)r.PriorityGroup)
            .ThenBy(r => r.Id)
            .ToList();

        foreach (var request in ordered)
        {
            if (!Place(request, result)) continue;
            result.Waiting.Remove(request);
            placed++;
        }
        return placed;
    }

    private void ImproveByLocalSearch(ScheduleResult result)
    {
        var byId = result.Requests.ToDictionary(r => r.Id);

        for (int pass = 0; pass < LocalSearchPasses; pass++)
        {
            bool improved = false;

            foreach (var a in result.Appointments.ToList())
            {
                if (a.IsConfirmed) continue;                       // правило неизменяемости
                var r = byId[a.RequestId];
                if (r.PriorityGroup == PriorityGroup.ExactDoctorAndTime) continue;

                var doctor = _doctors.First(d => d.Id == a.DoctorId);
                int before = ScheduleQuality.CountGaps(result, _doctors, _horizon);

                foreach (var candidate in doctor.GetFreeSlots(_horizon))
                {
                    if (!MatchesPreference(r, doctor, candidate)) continue;
                    if (!IsRoomAvailable(doctor, candidate)) continue;

                    var original = new Slot(a.SlotStart, doctor.AppointmentDuration);
                    Move(a, doctor, candidate);

                    if (ScheduleQuality.CountGaps(result, _doctors, _horizon) < before)
                    { improved = true; break; }

                    Move(a, doctor, original);                     // откат
                }
            }
            if (!improved) break;
        }
    }

    private void Move(Appointment a, Doctor d, Slot to)
    {
        _horizon.Release(d.Id, d.Cabinet, a.SlotStart);
        a.SlotStart = to.Start;
        a.SlotEnd = to.End;
        _horizon.Occupy(d.Id, d.Cabinet, to.Start);
    }

    public double EvaluateObjective(ScheduleResult result)
    {
        int total = TotalSlots();
        int used = result.Appointments.Count;
        var load = _doctors.ToDictionary(d => d.Id, d => result.Appointments.Count(a => a.DoctorId == d.Id));
        double avg = load.Count == 0 ? 0 : load.Values.Average();
        double spread = load.Values.Sum(w => Math.Abs(w - avg));
        int satisfied = result.Appointments.Count(a =>
            result.Requests.First(r => r.Id == a.RequestId).PreferredDoctorId == a.DoctorId);

        return _weights.Alpha * used - _weights.Beta * (total - used)
             - _weights.Gamma * spread + _weights.Delta * satisfied;
    }

    private int TotalSlots()
    {
        int days = _horizon.WorkingDays().Count();
        return _doctors.Sum(d => d.SlotsPerDay * days);
    }
}