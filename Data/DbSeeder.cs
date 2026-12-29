using LeaveFlow.Models;
using LeaveFlow.Services;
using Microsoft.EntityFrameworkCore;

namespace LeaveFlow.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(LeaveFlowDbContext db)
    {
        await db.Database.EnsureCreatedAsync();

        if (await db.Users.AnyAsync())
            return;

        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var year = today.Year;

        // 1. Departments
        var eng = new Department { Name = "Engineering", Code = "ENG", Description = "Product engineering, QA, and cloud infrastructure", MinCoveragePercent = 65 };
        var hr = new Department { Name = "People & HR", Code = "HR", Description = "Human resources, talent, and workplace operations", MinCoveragePercent = 50 };
        var fin = new Department { Name = "Finance", Code = "FIN", Description = "Accounting, payroll, and financial planning", MinCoveragePercent = 60 };
        var sales = new Department { Name = "Sales & Growth", Code = "SLS", Description = "Commercial sales, partnerships, and customer success", MinCoveragePercent = 60 };

        db.Departments.AddRange(eng, hr, fin, sales);
        await db.SaveChangesAsync();

        // 2. Leave Types
        var annual = new LeaveType
        {
            Code = "ANN",
            Name = "Annual Leave",
            Description = "Paid annual vacation leave accrued yearly",
            Color = "#2563eb",
            DefaultDaysPerYear = 20,
            MaxCarryOverDays = 5,
            IsPaid = true,
            RequiresApproval = true,
            RequiresAttachmentAfterDays = 0,
            AllowsHalfDay = true,
            AllowsNegativeBalance = false,
            DeductsFromBalance = true,
            AccrualMode = AccrualMode.UpfrontAnnual,
            SortOrder = 1
        };
        var sick = new LeaveType
        {
            Code = "SCK",
            Name = "Sick Leave",
            Description = "Paid medical and illness recovery leave. Medical note required after 2 consecutive days.",
            Color = "#dc2626",
            DefaultDaysPerYear = 10,
            MaxCarryOverDays = 0,
            IsPaid = true,
            RequiresApproval = true,
            RequiresAttachmentAfterDays = 2,
            AllowsHalfDay = true,
            AllowsNegativeBalance = false,
            DeductsFromBalance = true,
            AccrualMode = AccrualMode.UpfrontAnnual,
            SortOrder = 2
        };
        var family = new LeaveType
        {
            Code = "FAM",
            Name = "Family Responsibility",
            Description = "Urgent family care, birth, or illness of immediate family",
            Color = "#7c3aed",
            DefaultDaysPerYear = 3,
            MaxCarryOverDays = 0,
            IsPaid = true,
            RequiresApproval = true,
            RequiresAttachmentAfterDays = 0,
            AllowsHalfDay = true,
            AllowsNegativeBalance = false,
            DeductsFromBalance = true,
            AccrualMode = AccrualMode.UpfrontAnnual,
            SortOrder = 3
        };
        var study = new LeaveType
        {
            Code = "STD",
            Name = "Study Leave",
            Description = "Exam preparation and approved professional training days",
            Color = "#0891b2",
            DefaultDaysPerYear = 5,
            MaxCarryOverDays = 2,
            IsPaid = true,
            RequiresApproval = true,
            RequiresAttachmentAfterDays = 1,
            AllowsHalfDay = true,
            AllowsNegativeBalance = false,
            DeductsFromBalance = true,
            AccrualMode = AccrualMode.UpfrontAnnual,
            SortOrder = 4
        };
        var compassionate = new LeaveType
        {
            Code = "CMP",
            Name = "Compassionate Leave",
            Description = "Bereavement leave for immediate family members",
            Color = "#475569",
            DefaultDaysPerYear = 5,
            MaxCarryOverDays = 0,
            IsPaid = true,
            RequiresApproval = true,
            RequiresAttachmentAfterDays = 0,
            AllowsHalfDay = false,
            AllowsNegativeBalance = false,
            DeductsFromBalance = true,
            AccrualMode = AccrualMode.UpfrontAnnual,
            SortOrder = 5
        };
        var unpaid = new LeaveType
        {
            Code = "UNP",
            Name = "Unpaid Leave",
            Description = "Approved unpaid personal leave outside annual entitlement",
            Color = "#d97706",
            DefaultDaysPerYear = 0,
            MaxCarryOverDays = 0,
            IsPaid = false,
            RequiresApproval = true,
            RequiresAttachmentAfterDays = 0,
            AllowsHalfDay = true,
            AllowsNegativeBalance = true,
            DeductsFromBalance = false,
            AccrualMode = AccrualMode.UpfrontAnnual,
            SortOrder = 6
        };

        var leaveTypes = new[] { annual, sick, family, study, compassionate, unpaid };
        db.LeaveTypes.AddRange(leaveTypes);
        await db.SaveChangesAsync();

        // 3. Users (All demo passwords: Password123!)
        AppUser CreateUser(string code, string name, string email, UserRole role, string title, int deptId, string color, DateOnly startDate, string phone, string empType = "Full-Time")
        {
            var (hash, salt) = PasswordHasher.HashPassword("Password123!");
            return new AppUser
            {
                EmployeeCode = code,
                FullName = name,
                Email = email,
                PasswordHash = hash,
                PasswordSalt = salt,
                Role = role,
                JobTitle = title,
                DepartmentId = deptId,
                AvatarColor = color,
                StartDate = startDate,
                Phone = phone,
                EmploymentType = empType,
                IsActive = true
            };
        }

        var admin = CreateUser("EMP-001", "Naledi Khumalo", "admin@leaveflow.local", UserRole.HRAdmin, "Head of People & HR", hr.Id, "#7c3aed", new DateOnly(2021, 3, 1), "+27 11 555 0101");
        var mgrEng = CreateUser("EMP-002", "Thabo Mokoena", "manager@leaveflow.local", UserRole.Manager, "Engineering Manager", eng.Id, "#2563eb", new DateOnly(2021, 8, 15), "+27 11 555 0102");
        var mgrFin = CreateUser("EMP-003", "Priya Naidoo", "priya.naidoo@leaveflow.local", UserRole.Manager, "Finance Manager", fin.Id, "#059669", new DateOnly(2022, 1, 10), "+27 11 555 0103");
        var mgrSales = CreateUser("EMP-004", "David Botha", "david.botha@leaveflow.local", UserRole.Manager, "Sales Director", sales.Id, "#d97706", new DateOnly(2022, 4, 1), "+27 11 555 0104");

        db.Users.AddRange(admin, mgrEng, mgrFin, mgrSales);
        await db.SaveChangesAsync();

        eng.HeadUserId = mgrEng.Id;
        hr.HeadUserId = admin.Id;
        fin.HeadUserId = mgrFin.Id;
        sales.HeadUserId = mgrSales.Id;

        var emp1 = CreateUser("EMP-005", "Lerato Dlamini", "employee@leaveflow.local", UserRole.Employee, "Senior Software Engineer", eng.Id, "#0891b2", new DateOnly(2023, 2, 1), "+27 11 555 0105");
        var emp2 = CreateUser("EMP-006", "Liam van der Merwe", "liam.vdm@leaveflow.local", UserRole.Employee, "Frontend Developer", eng.Id, "#4f46e5", new DateOnly(2023, 6, 12), "+27 11 555 0106");
        var emp3 = CreateUser("EMP-007", "Amina Patel", "amina.patel@leaveflow.local", UserRole.Employee, "QA Automation Engineer", eng.Id, "#db2777", new DateOnly(2024, 1, 15), "+27 11 555 0107");
        var emp4 = CreateUser("EMP-008", "Sipho Ndlovu", "sipho.ndlovu@leaveflow.local", UserRole.Employee, "Senior Accountant", fin.Id, "#0d9488", new DateOnly(2022, 9, 5), "+27 11 555 0108");
        var emp5 = CreateUser("EMP-009", "Chloe Jacobs", "chloe.jacobs@leaveflow.local", UserRole.Employee, "Account Executive", sales.Id, "#ea580c", new DateOnly(2023, 11, 1), "+27 11 555 0109");
        var emp6 = CreateUser("EMP-010", "Kagiso Sithole", "kagiso.sithole@leaveflow.local", UserRole.Employee, "HR Specialist", hr.Id, "#6366f1", new DateOnly(2024, 5, 20), "+27 11 555 0110");

        emp1.ManagerId = mgrEng.Id;
        emp2.ManagerId = mgrEng.Id;
        emp3.ManagerId = mgrEng.Id;
        emp4.ManagerId = mgrFin.Id;
        emp5.ManagerId = mgrSales.Id;
        emp6.ManagerId = admin.Id;
        mgrEng.ManagerId = admin.Id;
        mgrFin.ManagerId = admin.Id;
        mgrSales.ManagerId = admin.Id;

        var allUsers = new[] { admin, mgrEng, mgrFin, mgrSales, emp1, emp2, emp3, emp4, emp5, emp6 };
        db.Users.AddRange(emp1, emp2, emp3, emp4, emp5, emp6);
        await db.SaveChangesAsync();

        // 4. Company Settings
        var settings = new CompanySettings
        {
            CompanyName = "LeaveFlow Demo Corp",
            CountryPreset = "ZA",
            WorkingDaysCsv = "1,2,3,4,5",
            FiscalYearStartMonth = 1,
            AllowSelfRegistration = true,
            DefaultDepartmentId = eng.Id,
            DefaultManagerId = mgrEng.Id,
            MaxPendingDaysWarning = 2
        };
        db.CompanySettings.Add(settings);

        // 5. Public Holidays (South Africa 2026 & 2027)
        var holidays = HolidayPresets.GetPreset("ZA", year)
            .Concat(HolidayPresets.GetPreset("ZA", year + 1))
            .ToList();
        db.PublicHolidays.AddRange(holidays);

        // 6. Blackout Period (Month-end / Year-end Finance Close)
        db.BlackoutPeriods.Add(new BlackoutPeriod
        {
            Name = "Annual Financial Audit & Year-End Close",
            StartDate = new DateOnly(year, 12, 1),
            EndDate = new DateOnly(year, 12, 15),
            DepartmentId = fin.Id,
            BlockSubmissions = false,
            Reason = "Finance team required for annual audit sign-off. Manager exception required."
        });

        await db.SaveChangesAsync();

        // 7. Seed Balances for current year
        var rnd = new Random(42);
        var balances = new Dictionary<(int userId, int typeId), LeaveBalance>();

        foreach (var u in allUsers)
        {
            foreach (var lt in leaveTypes)
            {
                decimal carry = lt.Code == "ANN" ? (u.Role == UserRole.HRAdmin ? 3 : rnd.Next(0, 5)) : 0;
                var bal = new LeaveBalance
                {
                    UserId = u.Id,
                    LeaveTypeId = lt.Id,
                    Year = year,
                    AllocatedDays = lt.DefaultDaysPerYear,
                    CarriedOverDays = carry,
                    AdjustmentDays = 0,
                    UsedDays = 0,
                    PendingDays = 0
                };
                db.LeaveBalances.Add(bal);
                balances[(u.Id, lt.Id)] = bal;

                if (lt.DefaultDaysPerYear > 0)
                {
                    db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                    {
                        UserId = u.Id,
                        LeaveTypeId = lt.Id,
                        Year = year,
                        TransactionType = BalanceTransactionType.Allocation,
                        DaysDelta = lt.DefaultDaysPerYear,
                        Reason = $"Annual {year} entitlement",
                        ActorName = "System"
                    });
                }
                if (carry > 0)
                {
                    db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                    {
                        UserId = u.Id,
                        LeaveTypeId = lt.Id,
                        Year = year,
                        TransactionType = BalanceTransactionType.CarryOver,
                        DaysDelta = carry,
                        Reason = $"Carried over from {year - 1}",
                        ActorName = "System"
                    });
                }
            }
        }
        await db.SaveChangesAsync();

        // Helper for finding working days relative to today
        DateOnly NextWorkday(DateOnly from, int offsetWorkdays)
        {
            var d = from;
            var step = offsetWorkdays >= 0 ? 1 : -1;
            var remaining = Math.Abs(offsetWorkdays);
            while (remaining > 0)
            {
                d = d.AddDays(step);
                if (d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
                    remaining--;
            }
            return d;
        }

        var holidayDates = holidays.Select(h => h.Date).ToHashSet();
        var workDays = new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
        int reqCounter = 1;

        void SeedRequest(AppUser user, LeaveType lt, DateOnly start, DateOnly end, LeaveStatus status, string reason, AppUser? approver = null, string? comment = null, HalfDayMode half = HalfDayMode.None, AppUser? handover = null)
        {
            var days = LeaveCalculator.CalculateWorkingDays(start, end, half, workDays, holidayDates);
            if (days <= 0) days = 1;

            var req = new LeaveRequest
            {
                RequestNumber = $"LV-{year}-{reqCounter:D4}",
                UserId = user.Id,
                LeaveTypeId = lt.Id,
                StartDate = start,
                EndDate = end,
                HalfDayMode = half,
                TotalDays = days,
                Reason = reason,
                Status = status,
                ApproverId = status is LeaveStatus.Approved or LeaveStatus.Rejected ? approver?.Id : null,
                ManagerComment = comment,
                ReviewedAt = status is LeaveStatus.Approved or LeaveStatus.Rejected ? now.AddDays(-rnd.Next(1, 10)) : null,
                HandoverToUserId = handover?.Id,
                HandoverNotes = handover != null ? $"Please monitor urgent tickets and client queries with {handover.FullName}." : null,
                CreatedAt = now.AddDays(-rnd.Next(2, 25)),
                UpdatedAt = now.AddDays(-rnd.Next(0, 2))
            };
            reqCounter++;
            db.LeaveRequests.Add(req);

            if (lt.DeductsFromBalance && balances.TryGetValue((user.Id, lt.Id), out var bal))
            {
                if (status == LeaveStatus.Approved) bal.UsedDays += days;
                else if (status == LeaveStatus.Pending) bal.PendingDays += days;
            }
        }

        // Seed past approved leave
        SeedRequest(emp1, annual, NextWorkday(today, -45), NextWorkday(today, -41), LeaveStatus.Approved, "Family vacation to Cape Town", mgrEng, "Approved! Enjoy your break.", handover: emp2);
        SeedRequest(emp1, sick, NextWorkday(today, -22), NextWorkday(today, -21), LeaveStatus.Approved, "Flu recovery", mgrEng, "Get well soon!");
        SeedRequest(emp2, annual, NextWorkday(today, -35), NextWorkday(today, -32), LeaveStatus.Approved, "Short coastal break", mgrEng, "Approved.");
        SeedRequest(emp3, study, NextWorkday(today, -18), NextWorkday(today, -17), LeaveStatus.Approved, "ISTQB certification exam prep", mgrEng, "Good luck on the exam!");
        SeedRequest(emp4, annual, NextWorkday(today, -50), NextWorkday(today, -46), LeaveStatus.Approved, "Mid-year recharge", mgrFin, "Approved.");
        SeedRequest(emp5, family, NextWorkday(today, -15), NextWorkday(today, -15), LeaveStatus.Approved, "Child school emergency", mgrSales, "No problem, family first.");
        SeedRequest(emp6, annual, NextWorkday(today, -28), NextWorkday(today, -26), LeaveStatus.Approved, "Long weekend trip", admin, "Approved.");

        // Seed currently active approved leave (so "On Leave Today" KPI > 0!)
        SeedRequest(emp2, annual, NextWorkday(today, -1), NextWorkday(today, 2), LeaveStatus.Approved, "Attending brother's wedding", mgrEng, "Congratulations to your family!", handover: emp1);
        SeedRequest(emp4, sick, today, today, LeaveStatus.Approved, "Dental surgery recovery", mgrFin, "Take care!", half: HalfDayMode.None);

        // Seed upcoming approved leave
        SeedRequest(emp3, annual, NextWorkday(today, 10), NextWorkday(today, 14), LeaveStatus.Approved, "Summer holiday trip", mgrEng, "All covered with the sprint plan.", handover: emp1);
        SeedRequest(emp5, annual, NextWorkday(today, 18), NextWorkday(today, 22), LeaveStatus.Approved, "Hiking trip in Drakensberg", mgrSales, "Enjoy!");

        // Seed pending approvals (with deliberate overlap for Thabo's Engineering queue!)
        SeedRequest(emp1, annual, NextWorkday(today, 11), NextWorkday(today, 15), LeaveStatus.Pending, "Annual family reunion", handover: emp2);
        SeedRequest(emp3, study, NextWorkday(today, 25), NextWorkday(today, 25), LeaveStatus.Pending, "Cloud certification afternoon exam", half: HalfDayMode.Afternoon);
        SeedRequest(emp6, annual, NextWorkday(today, 8), NextWorkday(today, 10), LeaveStatus.Pending, "Personal rest days");
        SeedRequest(mgrSales, annual, NextWorkday(today, 14), NextWorkday(today, 17), LeaveStatus.Pending, "Conference extension break");

        // Seed rejected & draft
        SeedRequest(emp1, unpaid, NextWorkday(today, -10), NextWorkday(today, -8), LeaveStatus.Rejected, "Personal project week", mgrEng, "Sprint release deadline collided with these dates. Happy to approve the following week.");
        SeedRequest(emp1, annual, NextWorkday(today, 35), NextWorkday(today, 39), LeaveStatus.Draft, "Tentative holiday planning");

        await db.SaveChangesAsync();

        // 8. Seed notifications
        db.Notifications.AddRange(
            new Notification
            {
                UserId = mgrEng.Id,
                Title = "New Leave Request Pending",
                Message = $"{emp1.FullName} requested Annual Leave (overlaps with {emp3.FullName}).",
                Type = "warning",
                RelatedEntityType = "LeaveRequest",
                CreatedAt = now.AddHours(-3)
            },
            new Notification
            {
                UserId = mgrEng.Id,
                Title = "Study Leave Request",
                Message = $"{emp3.FullName} submitted a half-day Study Leave request.",
                Type = "info",
                RelatedEntityType = "LeaveRequest",
                CreatedAt = now.AddHours(-8)
            },
            new Notification
            {
                UserId = emp1.Id,
                Title = "Leave Request Approved",
                Message = "Your sick leave request was approved by Thabo Mokoena.",
                Type = "success",
                RelatedEntityType = "LeaveRequest",
                IsRead = true,
                CreatedAt = now.AddDays(-14)
            },
            new Notification
            {
                UserId = admin.Id,
                Title = "Pending Executive Approval",
                Message = $"{mgrSales.FullName} and {emp6.FullName} have leave requests awaiting approval.",
                Type = "info",
                RelatedEntityType = "LeaveRequest",
                CreatedAt = now.AddHours(-5)
            }
        );

        // 9. Seed Audit Log
        db.AuditLogs.AddRange(
            new AuditLog { ActorUserId = admin.Id, ActorName = admin.FullName, Action = "SYSTEM_INITIALIZED", EntityType = "System", Details = $"Seeded {allUsers.Length} employees, {departmentsCount(db)} departments, and {holidays.Count} public holidays." },
            new AuditLog { ActorUserId = mgrEng.Id, ActorName = mgrEng.FullName, Action = "LEAVE_APPROVED", EntityType = "LeaveRequest", EntityId = "LV-2026-0001", Details = "Approved Annual Leave for Lerato Dlamini." },
            new AuditLog { ActorUserId = mgrEng.Id, ActorName = mgrEng.FullName, Action = "LEAVE_REJECTED", EntityType = "LeaveRequest", EntityId = "LV-2026-0016", Details = "Rejected Unpaid Leave for Lerato Dlamini (release conflict)." }
        );

        await db.SaveChangesAsync();
    }

    private static int departmentsCount(LeaveFlowDbContext db) => db.Departments.Local.Count;
}
