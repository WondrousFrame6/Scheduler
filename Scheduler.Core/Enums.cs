namespace Scheduler.Core;

public enum PriorityGroup { ExactDoctorAndTime = 1, DoctorOrPeriod = 2, NoPreference = 3 }
public enum RequestStatus { New = 0, Placed = 1, Waiting = 2, Cancelled = 3 }
public enum UserRole { Administrator = 0, Doctor = 1 }
public enum DayPeriod { Morning = 0, Afternoon = 1, Evening = 2 }