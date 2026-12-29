using System.Text;
using LeaveFlow.Data;
using LeaveFlow.Models;
using LeaveFlow.Services;
using Microsoft.EntityFrameworkCore;

namespace LeaveFlow.Endpoints;

public static class CalendarAndReportsEndpoints
{
    public static void MapCalendarAndReportsEndpoints(this WebApplication app)
    {
        var cal = app.MapGroup("/api/calendar").RequireAuthorization();

        // Month calendar + team timeline data
        cal.MapGet("/events", async (
            HttpContext http,
            LeaveFlowDbContext db,
            int year,
            int month,
            int? departmentId = null,
            int? leaveTypeId = null,
            bool myOnly = false) =>
        {
            var meId = http.User.GetUserId();
            var me = await db.Users.FindAsync(meId);
            if (me == null) return Results.Unauthorized();

            var firstDay = new DateOnly(year, month, 1);
            var lastDay = new DateOnly(year, month, DateTime.DaysInMonth(year, month));

            var holidays = await db.PublicHolidays
                .Where(h => h.Date >= firstDay && h.Date <= lastDay)
                .OrderBy(h => h.Date)
                .Select(h => new { h.Id, h.Name, date = h.Date.ToString("yyyy-MM-dd"), h.Description })
                .ToListAsync();

            var blackouts = await db.BlackoutPeriods
                .Include(b => b.Department)
                .Where(b => b.StartDate <= lastDay && b.EndDate >= firstDay)
                .Select(b => new
                {
                    b.Id, b.Name,
                    startDate = b.StartDate.ToString("yyyy-MM-dd"),
                    endDate = b.EndDate.ToString("yyyy-MM-dd"),
                    b.BlockSubmissions,
                    departmentName = b.Department != null ? b.Department.Name : "All Departments"
                }).ToListAsync();

            var q = db.LeaveRequests
                .Include(r => r.User).ThenInclude(u => u!.Department)
                .Include(r => r.LeaveType)
                .Where(r => r.StartDate <= lastDay && r.EndDate >= firstDay
                            && (r.Status == LeaveStatus.Approved || r.Status == LeaveStatus.Pending));

            if (myOnly)
            {
                q = q.Where(r => r.UserId == meId);
            }
            else if (me.Role == UserRole.Employee)
            {
                // Employees see their own requests (incl. pending) + approved leave of teammates in same dept (no private reasons)
                q = q.Where(r => r.UserId == meId || (r.Status == LeaveStatus.Approved && r.User != null && r.User.DepartmentId == me.DepartmentId));
            }
            else if (me.Role == UserRole.Manager && departmentId == null)
            {
                q = q.Where(r => r.UserId == meId || (r.User != null && (r.User.DepartmentId == me.DepartmentId || r.User.ManagerId == meId)));
            }

            if (departmentId.HasValue && me.Role != UserRole.Employee)
                q = q.Where(r => r.User != null && r.User.DepartmentId == departmentId.Value);
            if (leaveTypeId.HasValue)
                q = q.Where(r => r.LeaveTypeId == leaveTypeId.Value);

            var reqs = await q.OrderBy(r => r.User!.FullName).ThenBy(r => r.StartDate).ToListAsync();

            // Employees list for timeline matrix
            var empQ = db.Users.Include(u => u.Department).Where(u => u.IsActive);
            if (myOnly) empQ = empQ.Where(u => u.Id == meId);
            else if (me.Role == UserRole.Employee) empQ = empQ.Where(u => u.DepartmentId == me.DepartmentId || u.Id == meId);
            else if (departmentId.HasValue) empQ = empQ.Where(u => u.DepartmentId == departmentId.Value);
            else if (me.Role == UserRole.Manager) empQ = empQ.Where(u => u.DepartmentId == me.DepartmentId || u.ManagerId == meId || u.Id == meId);

            var employees = await empQ.OrderBy(u => u.Department!.Name).ThenBy(u => u.FullName).Select(u => new
            {
                id = u.Id,
                fullName = u.FullName,
                jobTitle = u.JobTitle,
                avatarColor = u.AvatarColor,
                departmentName = u.Department != null ? u.Department.Name : ""
            }).ToListAsync();

            var events = reqs.Select(r => new
            {
                id = r.Id,
                requestNumber = r.RequestNumber,
                userId = r.UserId,
                employeeName = r.User?.FullName ?? "",
                avatarColor = r.User?.AvatarColor ?? "#2563eb",
                departmentName = r.User?.Department?.Name ?? "",
                leaveTypeId = r.LeaveTypeId,
                leaveTypeName = r.UserId == meId || me.Role != UserRole.Employee ? (r.LeaveType?.Name ?? "") : "Out of Office",
                color = r.UserId == meId || me.Role != UserRole.Employee ? (r.LeaveType?.Color ?? "#2563eb") : "#64748b",
                startDate = r.StartDate.ToString("yyyy-MM-dd"),
                endDate = r.EndDate.ToString("yyyy-MM-dd"),
                halfDayMode = r.HalfDayMode.ToString(),
                totalDays = r.TotalDays,
                status = r.Status.ToString(),
                isOwn = r.UserId == meId
            });

            var settings = await db.CompanySettings.FirstOrDefaultAsync();

            return Results.Ok(new
            {
                year, month,
                workingDaysCsv = settings?.WorkingDaysCsv ?? "1,2,3,4,5",
                holidays, blackouts, employees, events
            });
        });

        // iCal .ics export
        cal.MapGet("/export.ics", async (HttpContext http, LeaveFlowDbContext db, bool myOnly = true) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var year = DateTime.UtcNow.Year;

            var q = db.LeaveRequests
                .Include(r => r.User)
                .Include(r => r.LeaveType)
                .Where(r => r.Status == LeaveStatus.Approved && r.StartDate.Year >= year - 1);

            if (myOnly || meRole == UserRole.Employee)
                q = q.Where(r => r.UserId == meId);

            var reqs = await q.ToListAsync();
            var holidays = await db.PublicHolidays.Where(h => h.Date.Year >= year).ToListAsync();

            var items = reqs.Select(r => (
                Uid: r.RequestNumber,
                Summary: $"{r.User?.FullName} - {r.LeaveType?.Name}",
                Description: $"Request {r.RequestNumber} ({r.TotalDays:0.#} working days)",
                Start: r.StartDate,
                End: r.EndDate,
                Status: "CONFIRMED"
            )).Concat(holidays.Select(h => (
                Uid: $"HOL-{h.Id}",
                Summary: $"Public Holiday: {h.Name}",
                Description: h.Description ?? "Company Public Holiday",
                Start: h.Date,
                End: h.Date,
                Status: "CONFIRMED"
            )));

            var ics = IcsExporter.BuildCalendar("LeaveFlow Calendar", items);
            return Results.File(Encoding.UTF8.GetBytes(ics), "text/calendar", "leaveflow-calendar.ics");
        });

        // Public Holidays list
        app.MapGet("/api/holidays", async (LeaveFlowDbContext db, int? year) =>
        {
            var q = db.PublicHolidays.AsQueryable();
            if (year.HasValue) q = q.Where(h => h.Date.Year == year.Value);
            var list = await q.OrderBy(h => h.Date).Select(h => new
            {
                h.Id, h.Name,
                date = h.Date.ToString("yyyy-MM-dd"),
                year = h.Date.Year,
                h.IsRecurringAnnually, h.CountryPreset, h.Description
            }).ToListAsync();
            return Results.Ok(list);
        }).RequireAuthorization();

        app.MapGet("/api/blackouts", async (LeaveFlowDbContext db) =>
        {
            var list = await db.BlackoutPeriods.Include(b => b.Department).OrderBy(b => b.StartDate).Select(b => new
            {
                b.Id, b.Name,
                startDate = b.StartDate.ToString("yyyy-MM-dd"),
                endDate = b.EndDate.ToString("yyyy-MM-dd"),
                b.DepartmentId,
                departmentName = b.Department != null ? b.Department.Name : "All Departments",
                b.BlockSubmissions, b.Reason
            }).ToListAsync();
            return Results.Ok(list);
        }).RequireAuthorization();

        // Dashboard summary (role-aware)
        app.MapGet("/api/dashboard", async (HttpContext http, LeaveFlowDbContext db) =>
        {
            var meId = http.User.GetUserId();
            var me = await db.Users.Include(u => u.Department).FirstOrDefaultAsync(u => u.Id == meId);
            if (me == null) return Results.Unauthorized();

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var year = today.Year;

            await LeaveEndpoints.EnsureBalancesExist(db, meId, year);
            var myBalances = await db.LeaveBalances
                .Include(b => b.LeaveType)
                .Where(b => b.UserId == meId && b.Year == year && b.LeaveType != null && b.LeaveType.IsActive && b.LeaveType.DeductsFromBalance)
                .OrderBy(b => b.LeaveType!.SortOrder)
                .Select(b => new
                {
                    leaveTypeName = b.LeaveType!.Name,
                    code = b.LeaveType.Code,
                    color = b.LeaveType.Color,
                    totalEntitled = b.AllocatedDays + b.CarriedOverDays + b.AdjustmentDays,
                    usedDays = b.UsedDays,
                    pendingDays = b.PendingDays,
                    availableDays = (b.AllocatedDays + b.CarriedOverDays + b.AdjustmentDays) - b.UsedDays - b.PendingDays
                })
                .ToListAsync();

            var myRecent = await db.LeaveRequests
                .Include(r => r.LeaveType)
                .Where(r => r.UserId == meId)
                .OrderByDescending(r => r.CreatedAt)
                .Take(5)
                .Select(r => new
                {
                    r.Id, r.RequestNumber,
                    leaveTypeName = r.LeaveType!.Name,
                    color = r.LeaveType.Color,
                    startDate = r.StartDate.ToString("yyyy-MM-dd"),
                    endDate = r.EndDate.ToString("yyyy-MM-dd"),
                    r.TotalDays,
                    status = r.Status.ToString()
                })
                .ToListAsync();

            var upcomingHolidays = await db.PublicHolidays
                .Where(h => h.Date >= today)
                .OrderBy(h => h.Date)
                .Take(4)
                .Select(h => new { h.Name, date = h.Date.ToString("yyyy-MM-dd"), daysAway = h.Date.DayNumber - today.DayNumber })
                .ToListAsync();

            var onLeaveToday = await db.LeaveRequests
                .Include(r => r.User).ThenInclude(u => u!.Department)
                .Include(r => r.LeaveType)
                .Where(r => r.Status == LeaveStatus.Approved && r.StartDate <= today && r.EndDate >= today)
                .Select(r => new
                {
                    employeeName = r.User!.FullName,
                    avatarColor = r.User.AvatarColor,
                    departmentName = r.User.Department != null ? r.User.Department.Name : "",
                    leaveTypeName = me.Role == UserRole.Employee && r.UserId != meId ? "Out of Office" : r.LeaveType!.Name,
                    returnDate = r.EndDate.AddDays(1).ToString("yyyy-MM-dd")
                })
                .ToListAsync();

            var pendingForMe = new List<object>();
            if (me.Role is UserRole.Manager or UserRole.HRAdmin)
            {
                var q = db.LeaveRequests
                    .Include(r => r.User).ThenInclude(u => u!.Department)
                    .Include(r => r.LeaveType)
                    .Where(r => r.Status == LeaveStatus.Pending);

                if (me.Role == UserRole.Manager)
                {
                    var delegatedFromIds = await db.ApprovalDelegations
                        .Where(d => d.IsActive && d.DelegateId == meId && d.StartDate <= today && d.EndDate >= today)
                        .Select(d => d.DelegatorId)
                        .ToListAsync();
                    var managedIds = await db.Users
                        .Where(u => u.ManagerId == meId || (u.ManagerId.HasValue && delegatedFromIds.Contains(u.ManagerId.Value)))
                        .Select(u => u.Id)
                        .ToListAsync();
                    q = q.Where(r => managedIds.Contains(r.UserId));
                }

                var pendingItems = await q.OrderBy(r => r.StartDate).Take(5).ToListAsync();
                foreach (var p in pendingItems)
                {
                    pendingForMe.Add(new
                    {
                        id = p.Id,
                        requestNumber = p.RequestNumber,
                        employeeName = p.User?.FullName ?? "",
                        avatarColor = p.User?.AvatarColor ?? "#2563eb",
                        departmentName = p.User?.Department?.Name ?? "",
                        leaveTypeName = p.LeaveType?.Name ?? "",
                        color = p.LeaveType?.Color ?? "#2563eb",
                        startDate = p.StartDate.ToString("yyyy-MM-dd"),
                        endDate = p.EndDate.ToString("yyyy-MM-dd"),
                        totalDays = p.TotalDays
                    });
                }
            }

            var activeEmployees = await db.Users.CountAsync(u => u.IsActive);
            var totalPendingCount = await AuthEndpoints.GetPendingApprovalCountForUser(db, me);

            // Org annual utilization
            var annualType = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Code == "ANN");
            decimal avgUtilization = 0;
            if (annualType != null)
            {
                var annBals = await db.LeaveBalances.Where(b => b.LeaveTypeId == annualType.Id && b.Year == year).ToListAsync();
                if (annBals.Count > 0)
                {
                    var totalEntitled = annBals.Sum(b => b.AllocatedDays + b.CarriedOverDays + b.AdjustmentDays);
                    var totalUsed = annBals.Sum(b => b.UsedDays);
                    avgUtilization = totalEntitled > 0 ? Math.Round(totalUsed / totalEntitled * 100m, 1) : 0;
                }
            }

            // Monthly trend for current year
            var yearReqs = await db.LeaveRequests
                .Where(r => r.Status == LeaveStatus.Approved && r.StartDate.Year == year)
                .ToListAsync();
            var monthlyTrend = Enumerable.Range(1, 12).Select(m => new
            {
                month = new DateTime(year, m, 1).ToString("MMM"),
                days = yearReqs.Where(r => r.StartDate.Month == m).Sum(r => r.TotalDays)
            }).ToList();

            return Results.Ok(new
            {
                role = me.Role.ToString(),
                userName = me.FullName,
                departmentName = me.Department?.Name,
                stats = new
                {
                    activeEmployees,
                    onLeaveTodayCount = onLeaveToday.Count,
                    pendingApprovalsCount = totalPendingCount,
                    avgAnnualUtilization = avgUtilization,
                    myAnnualRemaining = myBalances.FirstOrDefault(b => b.code == "ANN")?.availableDays ?? 0,
                    myPendingCount = await db.LeaveRequests.CountAsync(r => r.UserId == meId && r.Status == LeaveStatus.Pending)
                },
                myBalances,
                myRecent,
                pendingForMe,
                onLeaveToday,
                upcomingHolidays,
                monthlyTrend
            });
        }).RequireAuthorization();

        // Full Analytics & Reports endpoint (Manager & HR Admin)
        var reports = app.MapGroup("/api/reports").RequireAuthorization();

        reports.MapGet("/analytics", async (HttpContext http, LeaveFlowDbContext db, int? year) =>
        {
            var meRole = http.User.GetUserRole();
            if (meRole == UserRole.Employee) return Results.Forbid();

            var targetYear = year ?? DateTime.UtcNow.Year;
            var approvedReqs = await db.LeaveRequests
                .Include(r => r.User).ThenInclude(u => u!.Department)
                .Include(r => r.LeaveType)
                .Where(r => r.Status == LeaveStatus.Approved && r.StartDate.Year == targetYear)
                .ToListAsync();

            var monthlyTrend = Enumerable.Range(1, 12).Select(m => new
            {
                month = new DateTime(targetYear, m, 1).ToString("MMM"),
                days = approvedReqs.Where(r => r.StartDate.Month == m).Sum(r => r.TotalDays),
                requests = approvedReqs.Count(r => r.StartDate.Month == m)
            }).ToList();

            var byType = approvedReqs
                .GroupBy(r => new { Name = r.LeaveType!.Name, Color = r.LeaveType.Color })
                .Select(g => new { name = g.Key.Name, color = g.Key.Color, days = g.Sum(r => r.TotalDays), count = g.Count() })
                .OrderByDescending(x => x.days)
                .ToList();

            var departments = await db.Departments.Include(d => d.Users).ToListAsync();
            var byDepartment = departments.Select(d =>
            {
                var headcount = d.Users.Count(u => u.IsActive);
                var days = approvedReqs.Where(r => r.User?.DepartmentId == d.Id).Sum(r => r.TotalDays);
                return new
                {
                    department = d.Name,
                    headcount,
                    totalDays = days,
                    avgDaysPerEmployee = headcount > 0 ? Math.Round(days / headcount, 1) : 0
                };
            }).OrderByDescending(x => x.totalDays).ToList();

            // Annual leave liability snapshot
            var annualType = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Code == "ANN");
            var liability = new List<object>();
            if (annualType != null)
            {
                var bals = await db.LeaveBalances
                    .Include(b => b.User).ThenInclude(u => u!.Department)
                    .Where(b => b.LeaveTypeId == annualType.Id && b.Year == targetYear && b.User != null && b.User.IsActive)
                    .ToListAsync();
                liability = bals
                    .Select(b => new
                    {
                        employeeCode = b.User!.EmployeeCode,
                        fullName = b.User.FullName,
                        department = b.User.Department?.Name ?? "",
                        entitled = b.TotalEntitled,
                        used = b.UsedDays,
                        pending = b.PendingDays,
                        available = b.AvailableDays,
                        utilizationPercent = b.TotalEntitled > 0 ? Math.Round(b.UsedDays / b.TotalEntitled * 100m, 1) : 0
                    })
                    .OrderByDescending(x => x.available)
                    .Cast<object>()
                    .ToList();
            }

            var totalPending = await db.LeaveRequests.CountAsync(r => r.Status == LeaveStatus.Pending);
            var totalApprovedDays = approvedReqs.Sum(r => r.TotalDays);
            var totalRejected = await db.LeaveRequests.CountAsync(r => r.Status == LeaveStatus.Rejected && r.StartDate.Year == targetYear);

            return Results.Ok(new
            {
                year = targetYear,
                summary = new
                {
                    totalApprovedDays,
                    totalApprovedRequests = approvedReqs.Count,
                    totalPending,
                    totalRejected,
                    totalUnusedAnnualDays = liability.Sum(x => (decimal)x.GetType().GetProperty("available")!.GetValue(x)!)
                },
                monthlyTrend,
                byType,
                byDepartment,
                liability
            });
        });

        reports.MapGet("/export/requests.csv", async (HttpContext http, LeaveFlowDbContext db, int? year, string? status, int? departmentId) =>
        {
            var meRole = http.User.GetUserRole();
            if (meRole == UserRole.Employee) return Results.Forbid();

            var q = db.LeaveRequests
                .Include(r => r.User).ThenInclude(u => u!.Department)
                .Include(r => r.LeaveType)
                .Include(r => r.Approver)
                .AsQueryable();
            if (year.HasValue) q = q.Where(r => r.StartDate.Year == year.Value);
            if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<LeaveStatus>(status, true, out var st)) q = q.Where(r => r.Status == st);
            if (departmentId.HasValue) q = q.Where(r => r.User != null && r.User.DepartmentId == departmentId.Value);

            var rows = await q.OrderByDescending(r => r.StartDate).ToListAsync();
            var csv = CsvHelper.ToCsv(
                new[] { "Request #", "Employee Code", "Employee Name", "Department", "Leave Type", "Paid", "Start Date", "End Date", "Half-Day", "Working Days", "Status", "Approver", "Reason", "Manager Comment", "Submitted At" },
                rows.Select(r => new object?[]
                {
                    r.RequestNumber, r.User?.EmployeeCode, r.User?.FullName, r.User?.Department?.Name,
                    r.LeaveType?.Name, r.LeaveType?.IsPaid == true ? "Yes" : "No",
                    r.StartDate.ToString("yyyy-MM-dd"), r.EndDate.ToString("yyyy-MM-dd"),
                    r.HalfDayMode.ToString(), r.TotalDays, r.Status.ToString(),
                    r.Approver?.FullName, r.Reason, r.ManagerComment, r.CreatedAt.ToString("yyyy-MM-dd HH:mm")
                })
            );

            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv", $"leaveflow-requests-{year ?? DateTime.UtcNow.Year}.csv");
        });

        reports.MapGet("/export/balances.csv", async (HttpContext http, LeaveFlowDbContext db, int? year) =>
        {
            var meRole = http.User.GetUserRole();
            if (meRole == UserRole.Employee) return Results.Forbid();

            var targetYear = year ?? DateTime.UtcNow.Year;
            var rows = await db.LeaveBalances
                .Include(b => b.User).ThenInclude(u => u!.Department)
                .Include(b => b.LeaveType)
                .Where(b => b.Year == targetYear && b.User != null && b.User.IsActive)
                .OrderBy(b => b.User!.EmployeeCode).ThenBy(b => b.LeaveType!.SortOrder)
                .ToListAsync();

            var csv = CsvHelper.ToCsv(
                new[] { "Year", "Employee Code", "Employee Name", "Department", "Leave Type", "Allocated", "Carried Over", "Adjustments", "Total Entitled", "Used", "Pending", "Available" },
                rows.Select(b => new object?[]
                {
                    b.Year, b.User?.EmployeeCode, b.User?.FullName, b.User?.Department?.Name,
                    b.LeaveType?.Name, b.AllocatedDays, b.CarriedOverDays, b.AdjustmentDays,
                    b.TotalEntitled, b.UsedDays, b.PendingDays, b.AvailableDays
                })
            );

            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv", $"leaveflow-balances-{targetYear}.csv");
        });
    }
}
