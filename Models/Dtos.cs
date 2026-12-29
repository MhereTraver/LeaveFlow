using LeaveFlow.Models;

namespace LeaveFlow.Models;

public record LoginRequest(string Email, string Password);
public record RegisterRequest(string FullName, string Email, string Password, string? JobTitle, string? Phone);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record UpdateProfileRequest(string FullName, string? Phone, string? JobTitle, string? PreferredTheme);

public record CreateLeaveRequestDto(
    int LeaveTypeId,
    DateOnly StartDate,
    DateOnly EndDate,
    HalfDayMode HalfDayMode,
    string Reason,
    int? HandoverToUserId,
    string? HandoverNotes,
    bool SaveAsDraft = false
);

public record DecisionDto(string? Comment);
public record BulkApproveDto(List<int> RequestIds, string? Comment);
public record CancelLeaveDto(string Reason);

public record CreateUserDto(
    string EmployeeCode,
    string FullName,
    string Email,
    string Password,
    UserRole Role,
    string JobTitle,
    string? Phone,
    string EmploymentType,
    DateOnly StartDate,
    int? DepartmentId,
    int? ManagerId
);

public record UpdateUserDto(
    string FullName,
    string Email,
    UserRole Role,
    string JobTitle,
    string? Phone,
    string EmploymentType,
    DateOnly StartDate,
    int? DepartmentId,
    int? ManagerId,
    bool IsActive
);

public record ResetPasswordDto(string NewPassword);

public record AdjustBalanceDto(int UserId, int LeaveTypeId, int Year, decimal DaysDelta, string Reason);

public record DepartmentDto(string Name, string Code, string? Description, int? HeadUserId, int MinCoveragePercent);

public record LeaveTypeDto(
    string Code,
    string Name,
    string Description,
    string Color,
    decimal DefaultDaysPerYear,
    decimal MaxCarryOverDays,
    bool IsPaid,
    bool RequiresApproval,
    int RequiresAttachmentAfterDays,
    bool AllowsHalfDay,
    bool AllowsNegativeBalance,
    bool DeductsFromBalance,
    AccrualMode AccrualMode,
    bool IsActive,
    int SortOrder
);

public record PublicHolidayDto(string Name, DateOnly Date, bool IsRecurringAnnually, string CountryPreset, string? Description);
public record HolidayPresetDto(string PresetCode, int Year, bool ReplaceExistingForYear);

public record BlackoutPeriodDto(string Name, DateOnly StartDate, DateOnly EndDate, int? DepartmentId, bool BlockSubmissions, string Reason);

public record DelegationDto(int DelegateId, DateOnly StartDate, DateOnly EndDate, string? Reason);

public record CompanySettingsDto(
    string CompanyName,
    string CountryPreset,
    string WorkingDaysCsv,
    int FiscalYearStartMonth,
    bool AllowSelfRegistration,
    int? DefaultDepartmentId,
    int? DefaultManagerId,
    int MaxPendingDaysWarning,
    string? SmtpHost,
    int SmtpPort,
    string? SmtpFromEmail,
    bool SmtpEnabled
);

public record CarryOverRunDto(int FromYear, int ToYear);
public record MonthlyAccrualRunDto(int Year, int Month);
