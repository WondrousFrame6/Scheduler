using Scheduler.Core;

namespace Scheduler.Data;

public static class DbSeeder
{
    public static void Seed(ScheduleContext db, DateTime horizonStart, int seed = 20261223)
    {
        db.Database.EnsureDeleted();
        db.Database.EnsureCreated();

        var admin = new User { Login = "admin", PasswordHash = PasswordHasher.Hash("admin"), Role = UserRole.Administrator };
        var doctorUser = new User { Login = "doctor1", PasswordHash = PasswordHasher.Hash("doctor"), Role = UserRole.Doctor };
        db.Users.AddRange(admin, doctorUser);

        var shiftStart = new TimeSpan(9, 0, 0);
        var shiftEnd = new TimeSpan(17, 0, 0);

        var doctors = new List<Doctor>
        {
            new() { FullName="Иванов И.И.",   Specialty="Терапевт",   AppointmentDuration=20,
                    ShiftStart=shiftStart, ShiftEnd=shiftEnd,
                    LunchStart=new TimeSpan(13,0,0), LunchEnd=new TimeSpan(13,30,0), Cabinet="101" },
            new() { FullName="Петров П.П.",   Specialty="Терапевт",   AppointmentDuration=20,
                    ShiftStart=shiftStart, ShiftEnd=shiftEnd,
                    LunchStart=new TimeSpan(13,0,0), LunchEnd=new TimeSpan(13,30,0), Cabinet="102" },
            new() { FullName="Сидоров С.С.",  Specialty="Хирург",     AppointmentDuration=30,
                    ShiftStart=shiftStart, ShiftEnd=shiftEnd,
                    LunchStart=new TimeSpan(13,0,0), LunchEnd=new TimeSpan(13,30,0), Cabinet="201" },
            new() { FullName="Смирнов А.А.",  Specialty="Стоматолог", AppointmentDuration=45,
                    ShiftStart=shiftStart, ShiftEnd=shiftEnd,
                    LunchStart=new TimeSpan(13,30,0), LunchEnd=new TimeSpan(14,0,0), Cabinet="301" }
        };
        db.Doctors.AddRange(doctors);

        db.Services.AddRange(
            new Service { Name = "Приём терапевта", Specialty = "Терапевт", NormDuration = 20 },
            new Service { Name = "Приём хирурга", Specialty = "Хирург", NormDuration = 30 },
            new Service { Name = "Приём стоматолога", Specialty = "Стоматолог", NormDuration = 45 });

        for (int i = 1; i <= 300; i++)
            db.Patients.Add(new Patient { FullName = $"Пациент {i:D3}", Phone = $"+7000{i:D7}" });

        db.SaveChanges();

        // Привязка учётной записи врача к первому врачу в списке.
        // Без этого фильтр "врач видит только своё расписание" не работает.
        var firstDoctor = db.Doctors.First();
        firstDoctor.UserId = doctorUser.Id;
        db.SaveChanges();

        var rnd = new Random(seed);
        var horizon = new PlanningHorizon(horizonStart, 5);
        var days = horizon.WorkingDays().ToList();
        var svc = db.Services.ToList();

        var plan = new (string Specialty, int G1, int G2, int G3)[]
        {
            ("Терапевт",   53, 82, 55),
            ("Хирург",     20, 30, 20),
            ("Стоматолог", 11, 17, 12)
        };

        var requests = new List<Request>();

        foreach (var (specialty, g1, g2, g3) in plan)
        {
            var docs = doctors.Where(d => d.Specialty == specialty).ToList();
            var service = svc.First(s => s.Specialty == specialty);

            void Add(PriorityGroup group)
            {
                var d = docs[rnd.Next(docs.Count)];
                var grid = days.SelectMany(day => d.GetDayGrid(day)).ToList();
                var slot = grid[rnd.Next(grid.Count)];

                var r = new Request
                {
                    PatientId = requests.Count + 1,
                    ServiceId = service.Id,
                    RequiredSpecialty = specialty,
                    Status = RequestStatus.New,
                    PriorityGroup = group
                };

                switch (group)
                {
                    case PriorityGroup.ExactDoctorAndTime:
                        r.PreferredDoctorId = d.Id;
                        r.PreferredDate = slot.Start.Date;
                        r.PreferredTime = slot.Start.TimeOfDay;
                        break;
                    case PriorityGroup.DoctorOrPeriod:
                        if (rnd.Next(2) == 0) r.PreferredDoctorId = d.Id;
                        else r.PreferredPeriod = (DayPeriod)rnd.Next(3);
                        r.PreferredDate = days[rnd.Next(days.Count)];
                        break;
                }
                requests.Add(r);
            }

            for (int i = 0; i < g1; i++) Add(PriorityGroup.ExactDoctorAndTime);
            for (int i = 0; i < g2; i++) Add(PriorityGroup.DoctorOrPeriod);
            for (int i = 0; i < g3; i++) Add(PriorityGroup.NoPreference);
        }

        requests = requests.OrderBy(_ => rnd.Next()).ToList();
        for (int i = 0; i < requests.Count; i++) requests[i].PatientId = i + 1;

        db.Requests.AddRange(requests);
        db.SaveChanges();
    }
}