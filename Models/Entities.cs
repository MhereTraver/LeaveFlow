namespace LeaveFlow.Models;

public enum UserRole
{
    Employee = 0,
    Manager = 1,
    HRAdmin = 2
}

public enum LeaveStatus
{
    Draft = 0,
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
    Withdrawn = 5
}

public enum HalfDayMode
{
    None = 0,
    Morning = 1,
    Afternoon = 2
}

public enum AccrualMode
{
    UpfrontAnnual = 0,
    MonthlyAccrual = 1
}

public enum BalanceTransactionType
{
    Opening = 0,
    Allocation = 1,
    Accrual = 2,
    CarryOver = 3,
    Adjustment = 4,
    Submitted = 5,
    Approved = 6,
    Rejected = 7,
    Cancelled = 8,
    Withdrawn = 9,
    Forfeited = 10
}

public class Department
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? HeadUserId { get; set; }
    public int MinCoveragePercent { get; set; } = 60;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<AppUser> Users { get; set; } = new List<AppUser>();
}

public class AppUser
{
    public int Id { get; set; }
    public string EmployeeCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Employee;
    public string JobTitle { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string EmploymentType { get; set; } = "Full-Time";
    public DateOnly StartDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public bool IsActive { get; set; } = true;
    public string PreferredTheme { get; set; } = "light";
    public string AvatarColor { get; set; } = "#2563eb";
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int? ManagerId { get; set; }
    public AppUser? Manager { get; set; }
    public ICollection<AppUser> DirectReports { get; set; } = new List<AppUser>();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

public class LeaveType
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Color { get; set; } = "#2563eb";
    public decimal DefaultDaysPerYear { get; set; } = 15;
    public decimal MaxCarryOverDays { get; set; } = 5;
    public bool IsPaid { get; set; } = true;
    public bool RequiresApproval { get; set; } = true;
    public int RequiresAttachmentAfterDays { get; set; } = 0;
    public bool AllowsHalfDay { get; set; } = true;
    public bool AllowsNegativeBalance { get; set; } = false;
    public bool DeductsFromBalance { get; set; } = true;
    public AccrualMode AccrualMode { get; set; } = AccrualMode.UpfrontAnnual;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 0;
}

public class LeaveBalance
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser? User { get; set; }
    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public int Year { get; set; }
    public decimal AllocatedDays { get; set; }
    public decimal CarriedOverDays { get; set; }
    public decimal AdjustmentDays { get; set; }
    public decimal UsedDays { get; set; }
    public decimal PendingDays { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public decimal TotalEntitled => AllocatedDays + CarriedOverDays + AdjustmentDays;
    public decimal AvailableDays => TotalEntitled - UsedDays - PendingDays;
}

public class LeaveBalanceTransaction
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser? User { get; set; }
    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public int Year { get; set; }
    public BalanceTransactionType TransactionType { get; set; }
    public decimal DaysDelta { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int? LeaveRequestId { get; set; }
    public int? ActorUserId { get; set; }
    public string ActorName { get; set; } = "System";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class LeaveRequest
{
    public int Id { get; set; }
    public string RequestNumber { get; set; } = string.Empty;
    public int UserId { get; set; }
    public AppUser? User { get; set; }
    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public HalfDayMode HalfDayMode { get; set; } = HalfDayMode.None;
    public decimal TotalDays { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int? HandoverToUserId { get; set; }
    public AppUser? HandoverToUser { get; set; }
    public string? HandoverNotes { get; set; }
    public LeaveStatus Status { get; set; } = LeaveStatus.Pending;
    public int? ApproverId { get; set; }
    public AppUser? Approver { get; set; }
    public string? ManagerComment { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? AttachmentFileName { get; set; }
    public string? AttachmentStoredName { get; set; }
    public string? AttachmentContentType { get; set; }
    public long? AttachmentSize { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class PublicHoliday
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public bool IsRecurringAnnually { get; set; } = false;
    public string CountryPreset { get; set; } = "ZA";
    public string? Description { get; set; }
}

public class BlackoutPeriod
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public bool BlockSubmissions { get; set; } = false;
    public string Reason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class ApprovalDelegation
{
    public int Id { get; set; }
    public int DelegatorId { get; set; }
    public AppUser? Delegator { get; set; }
    public int DelegateId { get; set; }
    public AppUser? Delegate { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string? Reason { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public AppUser? User { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Type { get; set; } = "info";
    public string? RelatedEntityType { get; set; }
    public int? RelatedEntityId { get; set; }
    public bool IsRead { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AuditLog
{
    public int Id { get; set; }
    public int? ActorUserId { get; set; }
    public string ActorName { get; set; } = "System";
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Details { get; set; } = string.Empty;
    public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class CompanySettings
{
    public int Id { get; set; }
    public string CompanyName { get; set; } = "LeaveFlow Demo Corp";
    public string CountryPreset { get; set; } = "ZA";
    public string WorkingDaysCsv { get; set; } = "1,2,3,4,5"; // Mon-Fri (DayOfWeek ints)
    public int FiscalYearStartMonth { get; set; } = 1;
    public bool AllowSelfRegistration { get; set; } = true;
    public int? DefaultDepartmentId { get; set; }
    public int? DefaultManagerId { get; set; }
    public int MaxPendingDaysWarning { get; set; } = 2;
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public string? SmtpFromEmail { get; set; }
    public bool SmtpEnabled { get; set; } = false;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class AccrualRunLog
{
    public int Id { get; set; }
    public int Year { get; set; }
    public int? Month { get; set; }
    public string RunType { get; set; } = string.Empty; // CarryOver | MonthlyAccrual
    public int? ExecutedByUserId { get; set; }
    public string ExecutedByName { get; set; } = string.Empty;
    public int AffectedEmployees { get; set; }
    public string Summary { get; set; } = string.Empty;
    public DateTime ExecutedAt { get; set; } = DateTime.UtcNow;
}
