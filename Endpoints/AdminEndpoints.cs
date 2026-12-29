using System.Text;
using LeaveFlow.Data;
using LeaveFlow.Models;
using LeaveFlow.Services;
using Microsoft.EntityFrameworkCore;

namespace LeaveFlow.Endpoints;

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        // Notifications (all authenticated users, scoped to own userId)
        var notif = app.MapGroup("/api/notifications").RequireAuthorization();
        notif.MapGet("/", async (HttpContext http, LeaveFlowDbContext db) =>
        {
            var meId = http.User.GetUserId();
            var items = await db.Notifications
                .Where(n => n.UserId == meId)
                .OrderByDescending(n => n.CreatedAt)
                .Take(50)
                .Select(n => new
                {
                    n.Id, n.Title, n.Message, n.Type,
                    n.RelatedEntityType, n.RelatedEntityId, n.IsRead, n.CreatedAt
                })
                .ToListAsync();
            return Results.Ok(items);
        });
        notif.MapPost("/{id:int}/read", async (int id, HttpContext http, LeaveFlowDbContext db) =>
        {
            var meId = http.User.GetUserId();
            var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == meId);
            if (n == null) return Results.NotFound();
            n.IsRead = true;
            await db.SaveChangesAsync();
            return Results.Ok();
        });
        notif.MapPost("/read-all", async (HttpContext http, LeaveFlowDbContext db) =>
        {
            var meId = http.User.GetUserId();
            await db.Notifications.Where(n => n.UserId == meId && !n.IsRead)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
            return Results.Ok();
        });

        // Public/Authenticated read for departments (needed in filters)
        app.MapGet("/api/departments", async (LeaveFlowDbContext db) =>
        {
            var users = await db.Users.Where(u => u.IsActive).ToListAsync();
            var list = await db.Departments.OrderBy(d => d.Name).ToListAsync();
            return Results.Ok(list.Select(d => new
            {
                d.Id, d.Name, d.Code, d.Description, d.HeadUserId,
                headName = users.FirstOrDefault(u => u.Id == d.HeadUserId)?.FullName,
                d.MinCoveragePercent,
                employeeCount = users.Count(u => u.DepartmentId == d.Id)
            }));
        }).RequireAuthorization();

        var admin = app.MapGroup("/api/admin").RequireAuthorization(policy => policy.RequireRole(nameof(UserRole.HRAdmin)));

        // === USERS CRUD ===
        admin.MapGet("/users", async (LeaveFlowDbContext db, string? search, int? departmentId, bool includeInactive = true) =>
        {
            var q = db.Users.Include(u => u.Department).Include(u => u.Manager).AsQueryable();
            if (!includeInactive) q = q.Where(u => u.IsActive);
            if (departmentId.HasValue) q = q.Where(u => u.DepartmentId == departmentId.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                q = q.Where(u => u.FullName.ToLower().Contains(term) || u.Email.ToLower().Contains(term) || u.EmployeeCode.ToLower().Contains(term));
            }
            var users = await q.OrderBy(u => u.EmployeeCode).ToListAsync();
            return Results.Ok(users.Select(AuthEndpoints.MapUser));
        });

        admin.MapPost("/users", async (CreateUserDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var email = (dto.Email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(dto.FullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(dto.Password))
                return Results.BadRequest(new { message = "Full name, email, and initial password are required." });
            if (await db.Users.AnyAsync(u => u.Email.ToLower() == email))
                return Results.Conflict(new { message = "Email address is already in use." });

            var code = string.IsNullOrWhiteSpace(dto.EmployeeCode) ? $"EMP-{await db.Users.CountAsync() + 1:D3}" : dto.EmployeeCode.Trim().ToUpper();
            if (await db.Users.AnyAsync(u => u.EmployeeCode == code))
                return Results.Conflict(new { message = $"Employee code {code} already exists." });

            var (hash, salt) = PasswordHasher.HashPassword(dto.Password);
            var palette = new[] { "#2563eb", "#0891b2", "#7c3aed", "#059669", "#d97706", "#db2777", "#4f46e5" };
            var user = new AppUser
            {
                EmployeeCode = code,
                FullName = dto.FullName.Trim(),
                Email = email,
                PasswordHash = hash,
                PasswordSalt = salt,
                Role = dto.Role,
                JobTitle = dto.JobTitle?.Trim() ?? "",
                Phone = dto.Phone?.Trim(),
                EmploymentType = string.IsNullOrWhiteSpace(dto.EmploymentType) ? "Full-Time" : dto.EmploymentType,
                StartDate = dto.StartDate,
                DepartmentId = dto.DepartmentId,
                ManagerId = dto.ManagerId,
                AvatarColor = palette[await db.Users.CountAsync() % palette.Length],
                IsActive = true
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            // Provision current year balances
            var year = DateTime.UtcNow.Year;
            var types = await db.LeaveTypes.Where(t => t.IsActive).ToListAsync();
            foreach (var lt in types)
            {
                db.LeaveBalances.Add(new LeaveBalance { UserId = user.Id, LeaveTypeId = lt.Id, Year = year, AllocatedDays = lt.DefaultDaysPerYear });
            }
            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "USER_CREATED", "User", user.EmployeeCode, $"Created employee {user.FullName} ({user.Role})");
            await db.SaveChangesAsync();

            await db.Entry(user).Reference(u => u.Department).LoadAsync();
            await db.Entry(user).Reference(u => u.Manager).LoadAsync();
            return Results.Created($"/api/admin/users/{user.Id}", AuthEndpoints.MapUser(user));
        });

        admin.MapPut("/users/{id:int}", async (int id, UpdateUserDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var user = await db.Users.FindAsync(id);
            if (user == null) return Results.NotFound();

            var email = (dto.Email ?? "").Trim().ToLowerInvariant();
            if (await db.Users.AnyAsync(u => u.Id != id && u.Email.ToLower() == email))
                return Results.Conflict(new { message = "Email already in use by another employee." });

            user.FullName = dto.FullName.Trim();
            user.Email = email;
            user.Role = dto.Role;
            user.JobTitle = dto.JobTitle?.Trim() ?? "";
            user.Phone = dto.Phone?.Trim();
            user.EmploymentType = dto.EmploymentType;
            user.StartDate = dto.StartDate;
            user.DepartmentId = dto.DepartmentId;
            user.ManagerId = dto.ManagerId == id ? null : dto.ManagerId;
            user.IsActive = dto.IsActive;

            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "USER_UPDATED", "User", user.EmployeeCode,
                $"Updated {user.FullName} (Role: {user.Role}, Active: {user.IsActive})");
            await db.SaveChangesAsync();
            return Results.Ok(AuthEndpoints.MapUser(user));
        });

        admin.MapPost("/users/{id:int}/reset-password", async (int id, ResetPasswordDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            if (string.IsNullOrWhiteSpace(dto.NewPassword) || dto.NewPassword.Length < 8)
                return Results.BadRequest(new { message = "Password must be at least 8 characters." });
            var user = await db.Users.FindAsync(id);
            if (user == null) return Results.NotFound();
            var (hash, salt) = PasswordHasher.HashPassword(dto.NewPassword);
            user.PasswordHash = hash;
            user.PasswordSalt = salt;
            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "PASSWORD_RESET", "User", user.EmployeeCode, $"Admin reset password for {user.FullName}");
            await db.SaveChangesAsync();
            return Results.Ok(new { message = $"Password reset for {user.FullName}." });
        });

        // Bulk CSV Employee Import (Legacy migration!)
        admin.MapPost("/users/import-csv", async (HttpRequest httpReq, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var form = await httpReq.ReadFormAsync();
            var file = form.Files.FirstOrDefault();
            if (file == null || file.Length == 0) return Results.BadRequest(new { message = "Please upload a CSV file." });

            using var sr = new StreamReader(file.OpenReadStream());
            var content = await sr.ReadToEndAsync();
            var lines = CsvHelper.ParseCsvLines(content);
            if (lines.Count < 2) return Results.BadRequest(new { message = "CSV must include a header row and at least one employee row." });

            var depts = await db.Departments.ToListAsync();
            var types = await db.LeaveTypes.Where(t => t.IsActive).ToListAsync();
            var year = DateTime.UtcNow.Year;
            var imported = 0;
            var skipped = new List<string>();
            var palette = new[] { "#2563eb", "#0891b2", "#7c3aed", "#059669", "#d97706", "#db2777" };
            var baseCount = await db.Users.CountAsync();

            // Expected columns: EmployeeCode, FullName, Email, Role, JobTitle, DepartmentCode, AnnualOpeningBalance
            for (int i = 1; i < lines.Count; i++)
            {
                var cols = lines[i];
                if (cols.Length < 3) { skipped.Add($"Row {i + 1}: missing required columns."); continue; }
                var code = cols[0].Trim();
                var name = cols[1].Trim();
                var email = cols[2].Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(email) || await db.Users.AnyAsync(u => u.Email.ToLower() == email || u.EmployeeCode == code))
                {
                    skipped.Add($"Row {i + 1} ({email}): duplicate or empty email/code.");
                    continue;
                }
                var role = cols.Length > 3 && Enum.TryParse<UserRole>(cols[3], true, out var r) ? r : UserRole.Employee;
                var title = cols.Length > 4 ? cols[4] : "Team Member";
                var deptCode = cols.Length > 5 ? cols[5] : "";
                var dept = depts.FirstOrDefault(d => d.Code.Equals(deptCode, StringComparison.OrdinalIgnoreCase) || d.Name.Equals(deptCode, StringComparison.OrdinalIgnoreCase));
                decimal? openingAnnual = cols.Length > 6 && decimal.TryParse(cols[6], out var oa) ? oa : null;

                var (hash, salt) = PasswordHasher.HashPassword("Welcome123!");
                var user = new AppUser
                {
                    EmployeeCode = string.IsNullOrWhiteSpace(code) ? $"IMP-{baseCount + imported + 1:D3}" : code.ToUpper(),
                    FullName = name,
                    Email = email,
                    PasswordHash = hash,
                    PasswordSalt = salt,
                    Role = role,
                    JobTitle = title,
                    DepartmentId = dept?.Id,
                    AvatarColor = palette[(baseCount + imported) % palette.Length],
                    StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                    IsActive = true
                };
                db.Users.Add(user);
                await db.SaveChangesAsync();

                foreach (var lt in types)
                {
                    var alloc = lt.Code == "ANN" && openingAnnual.HasValue ? openingAnnual.Value : lt.DefaultDaysPerYear;
                    db.LeaveBalances.Add(new LeaveBalance { UserId = user.Id, LeaveTypeId = lt.Id, Year = year, AllocatedDays = alloc });
                }
                imported++;
            }

            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "CSV_EMPLOYEE_IMPORT", "User", null, $"Imported {imported} employees, skipped {skipped.Count}");
            await db.SaveChangesAsync();
            return Results.Ok(new { imported, skipped, defaultPasswordNote = "Imported accounts use temporary password: Welcome123!" });
        });

        // === DEPARTMENTS CRUD ===
        admin.MapPost("/departments", async (DepartmentDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var code = dto.Code.Trim().ToUpper();
            if (await db.Departments.AnyAsync(d => d.Code == code || d.Name == dto.Name.Trim()))
                return Results.Conflict(new { message = "Department name or code already exists." });
            var dept = new Department
            {
                Name = dto.Name.Trim(),
                Code = code,
                Description = dto.Description?.Trim(),
                HeadUserId = dto.HeadUserId,
                MinCoveragePercent = Math.Clamp(dto.MinCoveragePercent, 0, 100)
            };
            db.Departments.Add(dept);
            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "DEPARTMENT_CREATED", "Department", code, $"Created department {dept.Name}");
            await db.SaveChangesAsync();
            return Results.Ok(dept);
        });

        admin.MapPut("/departments/{id:int}", async (int id, DepartmentDto dto, LeaveFlowDbContext db) =>
        {
            var dept = await db.Departments.FindAsync(id);
            if (dept == null) return Results.NotFound();
            dept.Name = dto.Name.Trim();
            dept.Code = dto.Code.Trim().ToUpper();
            dept.Description = dto.Description?.Trim();
            dept.HeadUserId = dto.HeadUserId;
            dept.MinCoveragePercent = Math.Clamp(dto.MinCoveragePercent, 0, 100);
            await db.SaveChangesAsync();
            return Results.Ok(dept);
        });

        // === LEAVE TYPES CRUD ===
        admin.MapPost("/leave-types", async (LeaveTypeDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var code = dto.Code.Trim().ToUpper();
            if (await db.LeaveTypes.AnyAsync(t => t.Code == code))
                return Results.Conflict(new { message = $"Leave type code '{code}' already exists." });

            var lt = new LeaveType
            {
                Code = code,
                Name = dto.Name.Trim(),
                Description = dto.Description?.Trim() ?? "",
                Color = dto.Color,
                DefaultDaysPerYear = dto.DefaultDaysPerYear,
                MaxCarryOverDays = dto.MaxCarryOverDays,
                IsPaid = dto.IsPaid,
                RequiresApproval = dto.RequiresApproval,
                RequiresAttachmentAfterDays = dto.RequiresAttachmentAfterDays,
                AllowsHalfDay = dto.AllowsHalfDay,
                AllowsNegativeBalance = dto.AllowsNegativeBalance,
                DeductsFromBalance = dto.DeductsFromBalance,
                AccrualMode = dto.AccrualMode,
                IsActive = dto.IsActive,
                SortOrder = dto.SortOrder
            };
            db.LeaveTypes.Add(lt);
            await db.SaveChangesAsync();

            // Provision balances for all active users for current year
            var year = DateTime.UtcNow.Year;
            var userIds = await db.Users.Where(u => u.IsActive).Select(u => u.Id).ToListAsync();
            foreach (var uid in userIds)
                db.LeaveBalances.Add(new LeaveBalance { UserId = uid, LeaveTypeId = lt.Id, Year = year, AllocatedDays = lt.DefaultDaysPerYear });

            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "LEAVE_TYPE_CREATED", "LeaveType", lt.Code, $"Created {lt.Name} ({lt.DefaultDaysPerYear} days/yr)");
            await db.SaveChangesAsync();
            return Results.Ok(lt);
        });

        admin.MapPut("/leave-types/{id:int}", async (int id, LeaveTypeDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var lt = await db.LeaveTypes.FindAsync(id);
            if (lt == null) return Results.NotFound();
            lt.Name = dto.Name.Trim();
            lt.Description = dto.Description?.Trim() ?? "";
            lt.Color = dto.Color;
            lt.DefaultDaysPerYear = dto.DefaultDaysPerYear;
            lt.MaxCarryOverDays = dto.MaxCarryOverDays;
            lt.IsPaid = dto.IsPaid;
            lt.RequiresApproval = dto.RequiresApproval;
            lt.RequiresAttachmentAfterDays = dto.RequiresAttachmentAfterDays;
            lt.AllowsHalfDay = dto.AllowsHalfDay;
            lt.AllowsNegativeBalance = dto.AllowsNegativeBalance;
            lt.DeductsFromBalance = dto.DeductsFromBalance;
            lt.AccrualMode = dto.AccrualMode;
            lt.IsActive = dto.IsActive;
            lt.SortOrder = dto.SortOrder;
            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "LEAVE_TYPE_UPDATED", "LeaveType", lt.Code, $"Updated {lt.Name} policy");
            await db.SaveChangesAsync();
            return Results.Ok(lt);
        });

        // === BALANCE ADJUSTMENTS ===
        admin.MapGet("/balances", async (LeaveFlowDbContext db, int? year, int? departmentId) =>
        {
            var targetYear = year ?? DateTime.UtcNow.Year;
            var users = await db.Users.Include(u => u.Department).Where(u => u.IsActive && (!departmentId.HasValue || u.DepartmentId == departmentId.Value)).OrderBy(u => u.EmployeeCode).ToListAsync();
            var types = await db.LeaveTypes.Where(t => t.IsActive && t.DeductsFromBalance).OrderBy(t => t.SortOrder).ToListAsync();
            var bals = await db.LeaveBalances.Where(b => b.Year == targetYear).ToListAsync();

            return Results.Ok(new
            {
                year = targetYear,
                leaveTypes = types.Select(t => new { t.Id, t.Code, t.Name, t.Color }),
                rows = users.Select(u => new
                {
                    userId = u.Id,
                    employeeCode = u.EmployeeCode,
                    fullName = u.FullName,
                    departmentName = u.Department?.Name ?? "",
                    balances = types.Select(t =>
                    {
                        var b = bals.FirstOrDefault(x => x.UserId == u.Id && x.LeaveTypeId == t.Id);
                        return new
                        {
                            leaveTypeId = t.Id,
                            code = t.Code,
                            allocated = b?.AllocatedDays ?? 0,
                            carriedOver = b?.CarriedOverDays ?? 0,
                            adjustment = b?.AdjustmentDays ?? 0,
                            used = b?.UsedDays ?? 0,
                            pending = b?.PendingDays ?? 0,
                            available = b?.AvailableDays ?? 0
                        };
                    })
                })
            });
        });

        admin.MapPost("/balances/adjust", async (AdjustBalanceDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Reason))
                return Results.BadRequest(new { message = "A reason is required for manual balance adjustments." });
            if (dto.DaysDelta == 0)
                return Results.BadRequest(new { message = "Adjustment days cannot be zero." });

            await LeaveEndpoints.EnsureBalancesExist(db, dto.UserId, dto.Year);
            var bal = await db.LeaveBalances.Include(b => b.User).Include(b => b.LeaveType)
                .FirstOrDefaultAsync(b => b.UserId == dto.UserId && b.LeaveTypeId == dto.LeaveTypeId && b.Year == dto.Year);
            if (bal == null) return Results.NotFound();

            bal.AdjustmentDays += dto.DaysDelta;
            bal.UpdatedAt = DateTime.UtcNow;

            var actorName = http.User.Identity?.Name ?? "HR Admin";
            db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
            {
                UserId = dto.UserId,
                LeaveTypeId = dto.LeaveTypeId,
                Year = dto.Year,
                TransactionType = BalanceTransactionType.Adjustment,
                DaysDelta = dto.DaysDelta,
                Reason = dto.Reason.Trim(),
                ActorUserId = http.User.GetUserId(),
                ActorName = actorName
            });

            audit.Add(http.User.GetUserId(), actorName, "BALANCE_ADJUSTED", "LeaveBalance", $"{bal.User?.EmployeeCode}-{bal.LeaveType?.Code}",
                $"{(dto.DaysDelta > 0 ? "+" : "")}{dto.DaysDelta:0.#} day(s) for {bal.User?.FullName} ({bal.LeaveType?.Name}, {dto.Year}). Reason: {dto.Reason}");
            audit.Notify(dto.UserId, "Leave Balance Adjusted",
                $"Your {bal.LeaveType?.Name} ({dto.Year}) balance was adjusted by {(dto.DaysDelta > 0 ? "+" : "")}{dto.DaysDelta:0.#} day(s). Reason: {dto.Reason}",
                "info");
            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Balance adjusted.", availableDays = bal.AvailableDays });
        });

        // === YEAR-END CARRY-OVER ENGINE ===
        admin.MapGet("/accrual/carryover-preview", async (LeaveFlowDbContext db, int fromYear, int toYear) =>
        {
            var users = await db.Users.Include(u => u.Department).Where(u => u.IsActive).OrderBy(u => u.FullName).ToListAsync();
            var types = await db.LeaveTypes.Where(t => t.IsActive && t.DeductsFromBalance).ToListAsync();
            var fromBals = await db.LeaveBalances.Where(b => b.Year == fromYear).ToListAsync();
            var alreadyRun = await db.AccrualRunLogs.AnyAsync(l => l.RunType == "CarryOver" && l.Year == toYear);

            var preview = new List<object>();
            foreach (var u in users)
            {
                foreach (var lt in types)
                {
                    var fb = fromBals.FirstOrDefault(b => b.UserId == u.Id && b.LeaveTypeId == lt.Id);
                    var unused = Math.Max(0, (fb?.TotalEntitled ?? 0) - (fb?.UsedDays ?? 0));
                    var carry = Math.Min(unused, lt.MaxCarryOverDays);
                    var forfeited = Math.Max(0, unused - carry);
                    if (lt.Code == "ANN" || carry > 0 || forfeited > 0)
                    {
                        preview.Add(new
                        {
                            employeeName = u.FullName,
                            department = u.Department?.Name ?? "",
                            leaveType = lt.Name,
                            unusedDays = unused,
                            maxCarryOver = lt.MaxCarryOverDays,
                            carryOverDays = carry,
                            forfeitedDays = forfeited,
                            newAllocation = lt.DefaultDaysPerYear,
                            totalNextYear = lt.DefaultDaysPerYear + carry
                        });
                    }
                }
            }
            return Results.Ok(new { fromYear, toYear, alreadyRun, items = preview });
        });

        admin.MapPost("/accrual/run-carryover", async (CarryOverRunDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            if (dto.ToYear != dto.FromYear + 1)
                return Results.BadRequest(new { message = "Target year must be the year immediately following source year." });
            if (await db.AccrualRunLogs.AnyAsync(l => l.RunType == "CarryOver" && l.Year == dto.ToYear))
                return Results.Conflict(new { message = $"Year-end carry-over for {dto.ToYear} has already been executed." });

            var users = await db.Users.Where(u => u.IsActive).ToListAsync();
            var types = await db.LeaveTypes.Where(t => t.IsActive).ToListAsync();
            var actorId = http.User.GetUserId();
            var actorName = http.User.Identity?.Name ?? "HR Admin";
            decimal totalCarried = 0, totalForfeited = 0;

            foreach (var u in users)
            {
                foreach (var lt in types)
                {
                    var fb = await db.LeaveBalances.FirstOrDefaultAsync(b => b.UserId == u.Id && b.LeaveTypeId == lt.Id && b.Year == dto.FromYear);
                    var unused = Math.Max(0, (fb?.TotalEntitled ?? 0) - (fb?.UsedDays ?? 0));
                    var carry = lt.DeductsFromBalance ? Math.Min(unused, lt.MaxCarryOverDays) : 0;
                    var forfeited = lt.DeductsFromBalance ? Math.Max(0, unused - carry) : 0;

                    var existing = await db.LeaveBalances.FirstOrDefaultAsync(b => b.UserId == u.Id && b.LeaveTypeId == lt.Id && b.Year == dto.ToYear);
                    if (existing == null)
                    {
                        existing = new LeaveBalance
                        {
                            UserId = u.Id, LeaveTypeId = lt.Id, Year = dto.ToYear,
                            AllocatedDays = lt.AccrualMode == AccrualMode.UpfrontAnnual ? lt.DefaultDaysPerYear : 0,
                            CarriedOverDays = carry
                        };
                        db.LeaveBalances.Add(existing);
                    }
                    else
                    {
                        existing.CarriedOverDays = carry;
                    }

                    if (carry > 0)
                    {
                        db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                        {
                            UserId = u.Id, LeaveTypeId = lt.Id, Year = dto.ToYear,
                            TransactionType = BalanceTransactionType.CarryOver,
                            DaysDelta = carry, Reason = $"Carried over from {dto.FromYear}",
                            ActorUserId = actorId, ActorName = actorName
                        });
                    }
                    totalCarried += carry;
                    totalForfeited += forfeited;
                }
            }

            var summary = $"Processed {users.Count} employees: {totalCarried:0.#} days carried over into {dto.ToYear}, {totalForfeited:0.#} days forfeited.";
            db.AccrualRunLogs.Add(new AccrualRunLog { Year = dto.ToYear, RunType = "CarryOver", ExecutedByUserId = actorId, ExecutedByName = actorName, AffectedEmployees = users.Count, Summary = summary });
            audit.Add(actorId, actorName, "YEAR_END_CARRYOVER", "System", dto.ToYear.ToString(), summary);
            await db.SaveChangesAsync();
            return Results.Ok(new { message = summary });
        });

        admin.MapGet("/accrual/logs", async (LeaveFlowDbContext db) =>
        {
            var logs = await db.AccrualRunLogs.OrderByDescending(l => l.ExecutedAt).Take(20).ToListAsync();
            return Results.Ok(logs);
        });

        // === PUBLIC HOLIDAYS & PRESETS ===
        admin.MapPost("/holidays", async (PublicHolidayDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var h = new PublicHoliday { Name = dto.Name.Trim(), Date = dto.Date, IsRecurringAnnually = dto.IsRecurringAnnually, CountryPreset = dto.CountryPreset ?? "CUSTOM", Description = dto.Description?.Trim() };
            db.PublicHolidays.Add(h);
            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "HOLIDAY_ADDED", "PublicHoliday", dto.Date.ToString("yyyy-MM-dd"), $"Added {h.Name}");
            await db.SaveChangesAsync();
            return Results.Ok(h);
        });

        admin.MapDelete("/holidays/{id:int}", async (int id, LeaveFlowDbContext db) =>
        {
            var h = await db.PublicHolidays.FindAsync(id);
            if (h == null) return Results.NotFound();
            db.PublicHolidays.Remove(h);
            await db.SaveChangesAsync();
            return Results.Ok();
        });

        admin.MapPost("/holidays/load-preset", async (HolidayPresetDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            if (dto.ReplaceExistingForYear)
            {
                var existing = await db.PublicHolidays.Where(h => h.Date.Year == dto.Year).ToListAsync();
                db.PublicHolidays.RemoveRange(existing);
            }
            var preset = HolidayPresets.GetPreset(dto.PresetCode, dto.Year);
            var existingDates = await db.PublicHolidays.Where(h => h.Date.Year == dto.Year).Select(h => h.Date).ToHashSetAsync();
            var toAdd = dto.ReplaceExistingForYear ? preset : preset.Where(p => !existingDates.Contains(p.Date)).ToList();
            db.PublicHolidays.AddRange(toAdd);
            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "HOLIDAY_PRESET_LOADED", "PublicHoliday", dto.Year.ToString(), $"Loaded {toAdd.Count} holidays for preset {dto.PresetCode}");
            await db.SaveChangesAsync();
            return Results.Ok(new { added = toAdd.Count, message = $"Loaded {toAdd.Count} {dto.PresetCode} public holidays for {dto.Year}." });
        });

        // === BLACKOUT PERIODS ===
        admin.MapPost("/blackouts", async (BlackoutPeriodDto dto, LeaveFlowDbContext db) =>
        {
            if (dto.EndDate < dto.StartDate) return Results.BadRequest(new { message = "End date must be on or after start date." });
            var b = new BlackoutPeriod
            {
                Name = dto.Name.Trim(),
                StartDate = dto.StartDate,
                EndDate = dto.EndDate,
                DepartmentId = dto.DepartmentId,
                BlockSubmissions = dto.BlockSubmissions,
                Reason = dto.Reason?.Trim() ?? ""
            };
            db.BlackoutPeriods.Add(b);
            await db.SaveChangesAsync();
            return Results.Ok(b);
        });

        admin.MapDelete("/blackouts/{id:int}", async (int id, LeaveFlowDbContext db) =>
        {
            var b = await db.BlackoutPeriods.FindAsync(id);
            if (b == null) return Results.NotFound();
            db.BlackoutPeriods.Remove(b);
            await db.SaveChangesAsync();
            return Results.Ok();
        });

        // === AUDIT LOGS ===
        admin.MapGet("/audit-logs", async (LeaveFlowDbContext db, string? search, string? actionFilter, int limit = 150) =>
        {
            var q = db.AuditLogs.AsQueryable();
            if (!string.IsNullOrWhiteSpace(actionFilter)) q = q.Where(a => a.Action == actionFilter);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                q = q.Where(a => a.ActorName.ToLower().Contains(term) || a.Details.ToLower().Contains(term) || (a.EntityId != null && a.EntityId.ToLower().Contains(term)));
            }
            var items = await q.OrderByDescending(a => a.CreatedAt).Take(Math.Clamp(limit, 10, 500)).ToListAsync();
            return Results.Ok(items);
        });

        admin.MapGet("/audit-logs/export.csv", async (LeaveFlowDbContext db) =>
        {
            var logs = await db.AuditLogs.OrderByDescending(a => a.CreatedAt).Take(1000).ToListAsync();
            var csv = CsvHelper.ToCsv(
                new[] { "Timestamp (UTC)", "Actor", "Action", "Entity Type", "Entity ID", "Details" },
                logs.Select(a => new object?[] { a.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"), a.ActorName, a.Action, a.EntityType, a.EntityId, a.Details })
            );
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv", "leaveflow-audit-log.csv");
        });

        // === COMPANY SETTINGS ===
        admin.MapGet("/settings", async (LeaveFlowDbContext db) =>
        {
            var s = await db.CompanySettings.FirstOrDefaultAsync() ?? new CompanySettings();
            return Results.Ok(s);
        });

        admin.MapPut("/settings", async (CompanySettingsDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var s = await db.CompanySettings.FirstOrDefaultAsync();
            if (s == null) { s = new CompanySettings(); db.CompanySettings.Add(s); }
            s.CompanyName = dto.CompanyName.Trim();
            s.CountryPreset = dto.CountryPreset;
            s.WorkingDaysCsv = dto.WorkingDaysCsv;
            s.FiscalYearStartMonth = Math.Clamp(dto.FiscalYearStartMonth, 1, 12);
            s.AllowSelfRegistration = dto.AllowSelfRegistration;
            s.DefaultDepartmentId = dto.DefaultDepartmentId;
            s.DefaultManagerId = dto.DefaultManagerId;
            s.MaxPendingDaysWarning = dto.MaxPendingDaysWarning;
            s.SmtpHost = dto.SmtpHost?.Trim();
            s.SmtpPort = dto.SmtpPort;
            s.SmtpFromEmail = dto.SmtpFromEmail?.Trim();
            s.SmtpEnabled = dto.SmtpEnabled;
            s.UpdatedAt = DateTime.UtcNow;

            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "SETTINGS_UPDATED", "Settings", "1", $"Updated company settings ({s.CompanyName})");
            await db.SaveChangesAsync();
            return Results.Ok(s);
        });

        // === ONE-CLICK ZERO-COST SQLITE BACKUP ===
        admin.MapGet("/backup/download", async (IWebHostEnvironment env, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var dbPath = Path.Combine(env.ContentRootPath, "App_Data", "leaveflow.db");
            if (!File.Exists(dbPath)) return Results.NotFound(new { message = "Database file not found." });

            // Flush WAL into main db snapshot safely
            await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);");
            var tempCopy = Path.Combine(Path.GetTempPath(), $"leaveflow-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db");
            File.Copy(dbPath, tempCopy, true);
            var bytes = await File.ReadAllBytesAsync(tempCopy);
            File.Delete(tempCopy);

            audit.Add(http.User.GetUserId(), http.User.Identity?.Name ?? "Admin", "DATABASE_BACKUP", "System", null, "Downloaded SQLite database backup");
            await db.SaveChangesAsync();

            return Results.File(bytes, "application/octet-stream", $"leaveflow-backup-{DateTime.UtcNow:yyyyMMdd}.db");
        });
    }
}
