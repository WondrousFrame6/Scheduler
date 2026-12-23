using Microsoft.EntityFrameworkCore;
using Scheduler.Core;

namespace Scheduler.Data;

public sealed class ScheduleContext : DbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<Request> Requests => Set<Request>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<WaitingListItem> WaitingList => Set<WaitingListItem>();

    private readonly string _path;
    public ScheduleContext(string path) => _path = path;

    protected override void OnConfiguring(DbContextOptionsBuilder o) =>
        o.UseSqlite($"Data Source={_path}");

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(u => u.Login).IsUnique();
        b.Entity<Doctor>().HasIndex(d => d.UserId).IsUnique();

        // Не более одного пациента в слоте.
        b.Entity<Appointment>()
            .HasIndex(a => new { a.DoctorId, a.SlotStart })
            .IsUnique().HasFilter("[IsActive] = 1");

        // Однократное размещение заявки; частичный индекс хранит историю отмен.
        b.Entity<Appointment>()
            .HasIndex(a => a.RequestId)
            .IsUnique().HasFilter("[IsActive] = 1");

        b.Entity<WaitingListItem>().HasIndex(w => w.RequestId).IsUnique();
        b.Entity<Request>().Property(r => r.PriorityGroup).HasConversion<int>();
        b.Entity<Request>().Property(r => r.Status).HasConversion<int>();
        b.Entity<User>().Property(u => u.Role).HasConversion<int>();
    }
}