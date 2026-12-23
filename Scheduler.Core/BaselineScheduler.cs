namespace Scheduler.Core;

/// Шаблонное размещение: порядок поступления, предпочтения трактуются жёстко,
/// сортировки по приоритету и уплотнения графика нет.
public static class BaselineScheduler
{
    public static ScheduleResult Build(IReadOnlyList<Request> requests,
                                       IReadOnlyList<Doctor> doctors,
                                       PlanningHorizon horizon)
    {
        var result = new ScheduleResult { Requests = requests };

        foreach (var r in requests.Where(x => x.Status == RequestStatus.New).OrderBy(x => x.Id))
        {
            bool placed = false;

            var candidates = r.PreferredDoctorId.HasValue
                ? doctors.Where(d => d.Id == r.PreferredDoctorId)
                : doctors.Where(d => d.Specialty == r.RequiredSpecialty);

            foreach (var d in candidates)
            {
                if (d.Specialty != r.RequiredSpecialty) continue;

                foreach (var s in d.GetFreeSlots(horizon))
                {
                    if (s.OverlapsLunch(d) || !s.WithinShift(d)) continue;
                    if (horizon.IsCabinetOccupied(d.Cabinet, s.Start)) continue;
                    if (r.PreferredDate.HasValue && s.Start.Date != r.PreferredDate.Value.Date) continue;
                    if (r.PreferredTime.HasValue && s.Start.TimeOfDay != r.PreferredTime.Value) continue;
                    if (r.PreferredPeriod.HasValue && !InPeriod(s.Start, r.PreferredPeriod.Value)) continue;

                    result.Appointments.Add(new Appointment
                    {
                        RequestId = r.Id, DoctorId = d.Id,
                        SlotStart = s.Start, SlotEnd = s.End,
                        IsConfirmed = r.PriorityGroup == PriorityGroup.ExactDoctorAndTime,
                        IsActive = true
                    });
                    r.Status = RequestStatus.Placed;
                    horizon.Occupy(d.Id, d.Cabinet, s.Start);
                    placed = true;
                    break;
                }
                if (placed) break;
            }

            if (!placed) { r.Status = RequestStatus.Waiting; result.Waiting.Add(r); }
        }
        return result;
    }

    private static bool InPeriod(DateTime t, DayPeriod p) => p switch
    {
        DayPeriod.Morning => t.Hour < 12,
        DayPeriod.Afternoon => t.Hour >= 12 && t.Hour < 16,
        _ => t.Hour >= 16
    };
}