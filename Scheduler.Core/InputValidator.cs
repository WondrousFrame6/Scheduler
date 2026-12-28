namespace Scheduler.Core;

public sealed record ValidationResult(bool IsValid, string Message)
{
    public static ValidationResult Ok() => new(true, "");
    public static ValidationResult Fail(string m) => new(false, m);
}

public static class InputValidator
{
    public static ValidationResult Validate(IReadOnlyList<Doctor> doctors, IReadOnlyList<Request> requests)
    {
        if (doctors.Count == 0) return ValidationResult.Fail("Не заданы сведения о врачах.");
        if (requests.Count == 0) return ValidationResult.Fail("Не заданы заявки пациентов.");

        foreach (var d in doctors)
        {
            var error = ValidateDoctor(d);
            if (error != null) return ValidationResult.Fail(error);
        }

        return ValidationResult.Ok();
    }

    public static string? ValidateDoctor(Doctor d)
    {
        if (string.IsNullOrWhiteSpace(d.FullName))
            return "Не указано ФИО врача.";
        if (string.IsNullOrWhiteSpace(d.Specialty))
            return $"{d.FullName}: не указана специальность.";
        if (d.ShiftEnd <= d.ShiftStart)
            return $"{d.FullName}: конец смены не позже начала.";
        if (d.LunchEnd <= d.LunchStart)
            return $"{d.FullName}: некорректные границы обеда.";
        if (d.LunchStart < d.ShiftStart || d.LunchEnd > d.ShiftEnd)
            return $"{d.FullName}: обед выходит за границы смены.";
        if (d.AppointmentDuration <= 0)
            return $"{d.FullName}: неположительная длительность приёма.";
        if (d.SlotsPerDay == 0)
            return $"{d.FullName}: приём длиннее располагаемого времени смены.";
        return null;
    }
}