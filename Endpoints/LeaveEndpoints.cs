using LeaveFlow.Data;
using LeaveFlow.Models;
using LeaveFlow.Services;
using Microsoft.EntityFrameworkCore;

namespace LeaveFlow.Endpoints;

public static class LeaveEndpoints
{
    private static readonly string[] AllowedExtensions = { ".pdf", ".png", ".jpg", ".jpeg", ".webp" };
    private const long MaxAttachmentBytes = 5 * 1024 * 1024;

    public static void MapLeaveEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/leave").RequireAuthorization();

        // List leave types (visible to all signed-in users)
        group.MapGet("/types", async (LeaveFlowDbContext db, bool includeInactive = false) =>
        {
            var q = db.LeaveTypes.AsQueryable();
            if (!includeInactive) q = q.Where(t => t.IsActive);
            var types = await q.OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync();
            return Results.Ok(types);
        });

        // Colleague directory for handover selector (minimal safe info)
        group.MapGet("/colleagues", async (HttpContext http, LeaveFlowDbContext db) =>
        {
            var me = http.User.GetUserId();
            var list = await db.Users
                .Where(u => u.IsActive && u.Id != me)
                .Include(u => u.Department)
                .OrderBy(u => u.FullName)
                .Select(u => new
                {
                    id = u.Id,
                    fullName = u.FullName,
                    jobTitle = u.JobTitle,
                    departmentId = u.DepartmentId,
                    departmentName = u.Department != null ? u.Department.Name : "",
                    role = u.Role.ToString(),
                    avatarColor = u.AvatarColor
                })
                .ToListAsync();
            return Results.Ok(list);
        });

        // My balances (or HR/Manager viewing a specific employee)
        group.MapGet("/balances", async (HttpContext http, LeaveFlowDbContext db, int? userId, int? year) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var targetId = userId ?? meId;
            var targetYear = year ?? DateTime.UtcNow.Year;

            if (targetId != meId && meRole != UserRole.HRAdmin)
            {
                var isMyReport = await IsManagerOrDelegateOf(db, meId, targetId);
                if (!isMyReport) return Results.Forbid();
            }

            await EnsureBalancesExist(db, targetId, targetYear);

            var balances = await db.LeaveBalances
                .Include(b => b.LeaveType)
                .Where(b => b.UserId == targetId && b.Year == targetYear && b.LeaveType != null && b.LeaveType.IsActive)
                .OrderBy(b => b.LeaveType!.SortOrder)
                .ToListAsync();

            var result = balances.Select(b => new
            {
                id = b.Id,
                userId = b.UserId,
                leaveTypeId = b.LeaveTypeId,
                leaveTypeCode = b.LeaveType!.Code,
                leaveTypeName = b.LeaveType.Name,
                color = b.LeaveType.Color,
                isPaid = b.LeaveType.IsPaid,
                deductsFromBalance = b.LeaveType.DeductsFromBalance,
                allowsHalfDay = b.LeaveType.AllowsHalfDay,
                year = b.Year,
                allocatedDays = b.AllocatedDays,
                carriedOverDays = b.CarriedOverDays,
                adjustmentDays = b.AdjustmentDays,
                totalEntitled = b.TotalEntitled,
                usedDays = b.UsedDays,
                pendingDays = b.PendingDays,
                availableDays = b.AvailableDays
            });

            return Results.Ok(result);
        });

        // Balance transaction ledger
        group.MapGet("/balances/transactions", async (HttpContext http, LeaveFlowDbContext db, int? userId, int? year, int? leaveTypeId) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var targetId = userId ?? meId;
            if (targetId != meId && meRole != UserRole.HRAdmin)
                return Results.Forbid();

            var q = db.LeaveBalanceTransactions
                .Include(t => t.LeaveType)
                .Where(t => t.UserId == targetId);

            if (year.HasValue) q = q.Where(t => t.Year == year.Value);
            if (leaveTypeId.HasValue) q = q.Where(t => t.LeaveTypeId == leaveTypeId.Value);

            var items = await q.OrderByDescending(t => t.CreatedAt).Take(100).Select(t => new
            {
                id = t.Id,
                leaveTypeName = t.LeaveType != null ? t.LeaveType.Name : "",
                leaveTypeColor = t.LeaveType != null ? t.LeaveType.Color : "#64748b",
                year = t.Year,
                transactionType = t.TransactionType.ToString(),
                daysDelta = t.DaysDelta,
                reason = t.Reason,
                actorName = t.ActorName,
                createdAt = t.CreatedAt
            }).ToListAsync();

            return Results.Ok(items);
        });

        // Live preview: working days, holidays excluded, balance impact, overlaps, blackout warnings
        group.MapGet("/preview", async (
            HttpContext http,
            LeaveFlowDbContext db,
            int leaveTypeId,
            DateOnly startDate,
            DateOnly endDate,
            HalfDayMode halfDayMode = HalfDayMode.None,
            int? excludeRequestId = null) =>
        {
            var userId = http.User.GetUserId();
            var user = await db.Users.FindAsync(userId);
            if (user == null) return Results.Unauthorized();
            if (endDate < startDate)
                return Results.BadRequest(new { message = "End date cannot be earlier than start date." });

            var lt = await db.LeaveTypes.FindAsync(leaveTypeId);
            if (lt == null) return Results.NotFound(new { message = "Leave type not found." });

            var settings = await db.CompanySettings.FirstOrDefaultAsync();
            var workDays = LeaveCalculator.ParseWorkingDays(settings?.WorkingDaysCsv);
            var holidayMap = await db.PublicHolidays
                .Where(h => h.Date >= startDate && h.Date <= endDate)
                .ToDictionaryAsync(h => h.Date, h => h.Name);

            var days = LeaveCalculator.CalculateWorkingDays(startDate, endDate, halfDayMode, workDays, holidayMap.Keys.ToHashSet());
            var breakdown = LeaveCalculator.GetDayBreakdown(startDate, endDate, halfDayMode, workDays, holidayMap);

            await EnsureBalancesExist(db, userId, startDate.Year);
            var bal = await db.LeaveBalances.FirstOrDefaultAsync(b => b.UserId == userId && b.LeaveTypeId == leaveTypeId && b.Year == startDate.Year);
            var available = bal?.AvailableDays ?? 0;

            var ownOverlaps = await db.LeaveRequests
                .Include(r => r.LeaveType)
                .Where(r => r.UserId == userId
                            && r.Id != excludeRequestId
                            && (r.Status == LeaveStatus.Pending || r.Status == LeaveStatus.Approved)
                            && r.StartDate <= endDate && r.EndDate >= startDate)
                .Select(r => new { r.RequestNumber, r.StartDate, r.EndDate, status = r.Status.ToString(), leaveType = r.LeaveType!.Name })
                .ToListAsync();

            var teamOverlaps = await db.LeaveRequests
                .Include(r => r.User)
                .Where(r => r.UserId != userId
                            && r.User != null && r.User.DepartmentId == user.DepartmentId && user.DepartmentId != null
                            && (r.Status == LeaveStatus.Approved || r.Status == LeaveStatus.Pending)
                            && r.StartDate <= endDate && r.EndDate >= startDate)
                .Select(r => new
                {
                    employeeName = r.User!.FullName,
                    startDate = r.StartDate.ToString("yyyy-MM-dd"),
                    endDate = r.EndDate.ToString("yyyy-MM-dd"),
                    status = r.Status.ToString()
                })
                .ToListAsync();

            var blackouts = await db.BlackoutPeriods
                .Where(b => b.StartDate <= endDate && b.EndDate >= startDate && (b.DepartmentId == null || b.DepartmentId == user.DepartmentId))
                .Select(b => new { b.Name, b.StartDate, b.EndDate, b.BlockSubmissions, b.Reason })
                .ToListAsync();

            var attachmentRequired = lt.RequiresAttachmentAfterDays > 0 && days > lt.RequiresAttachmentAfterDays;
            var insufficientBalance = lt.DeductsFromBalance && !lt.AllowsNegativeBalance && days > available;

            return Results.Ok(new
            {
                totalDays = days,
                holidaysSkipped = holidayMap.Count,
                availableDays = available,
                projectedRemaining = lt.DeductsFromBalance ? available - days : available,
                insufficientBalance,
                attachmentRequired,
                attachmentAfterDays = lt.RequiresAttachmentAfterDays,
                ownOverlaps,
                teamOverlaps,
                blackouts,
                breakdown
            });
        });

        // List leave requests (scope: my | team | all)
        group.MapGet("/requests", async (
            HttpContext http,
            LeaveFlowDbContext db,
            string scope = "my",
            string? status = null,
            int? leaveTypeId = null,
            int? departmentId = null,
            string? search = null,
            int? year = null) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            var q = db.LeaveRequests
                .Include(r => r.User).ThenInclude(u => u!.Department)
                .Include(r => r.LeaveType)
                .Include(r => r.Approver)
                .Include(r => r.HandoverToUser)
                .AsQueryable();

            if (scope.Equals("team", StringComparison.OrdinalIgnoreCase))
            {
                if (meRole == UserRole.HRAdmin)
                {
                    // HR can see all
                }
                else if (meRole == UserRole.Manager)
                {
                    var delegatedFromIds = await db.ApprovalDelegations
                        .Where(d => d.IsActive && d.DelegateId == meId && d.StartDate <= today && d.EndDate >= today)
                        .Select(d => d.DelegatorId)
                        .ToListAsync();
                    var managedIds = await db.Users
                        .Where(u => u.ManagerId == meId || (u.ManagerId.HasValue && delegatedFromIds.Contains(u.ManagerId.Value)))
                        .Select(u => u.Id)
                        .ToListAsync();
                    q = q.Where(r => managedIds.Contains(r.UserId) && r.Status != LeaveStatus.Draft);
                }
                else
                {
                    return Results.Forbid();
                }
            }
            else if (scope.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                if (meRole != UserRole.HRAdmin) return Results.Forbid();
            }
            else
            {
                q = q.Where(r => r.UserId == meId);
            }

            if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<LeaveStatus>(status, true, out var st))
                q = q.Where(r => r.Status == st);
            if (leaveTypeId.HasValue)
                q = q.Where(r => r.LeaveTypeId == leaveTypeId.Value);
            if (departmentId.HasValue)
                q = q.Where(r => r.User != null && r.User.DepartmentId == departmentId.Value);
            if (year.HasValue)
                q = q.Where(r => r.StartDate.Year == year.Value || r.EndDate.Year == year.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                q = q.Where(r =>
                    r.RequestNumber.ToLower().Contains(term) ||
                    r.Reason.ToLower().Contains(term) ||
                    (r.User != null && r.User.FullName.ToLower().Contains(term)));
            }

            var items = await q.OrderByDescending(r => r.CreatedAt).Take(250).ToListAsync();

            // Compute overlap count for pending team requests
            var pendingList = items.Where(r => r.Status == LeaveStatus.Pending).ToList();
            var overlapMap = new Dictionary<int, List<string>>();
            if (scope is "team" or "all" && pendingList.Count > 0)
            {
                var minDate = pendingList.Min(r => r.StartDate);
                var maxDate = pendingList.Max(r => r.EndDate);
                var overlapping = await db.LeaveRequests
                    .Include(r => r.User)
                    .Where(r => (r.Status == LeaveStatus.Approved || r.Status == LeaveStatus.Pending)
                                && r.StartDate <= maxDate && r.EndDate >= minDate)
                    .ToListAsync();

                foreach (var p in pendingList)
                {
                    var deptId = p.User?.DepartmentId;
                    if (!deptId.HasValue) continue;
                    var others = overlapping
                        .Where(o => o.Id != p.Id && o.User != null && o.User.DepartmentId == deptId && o.StartDate <= p.EndDate && o.EndDate >= p.StartDate)
                        .Select(o => $"{o.User!.FullName} ({o.Status})")
                        .Distinct()
                        .ToList();
                    overlapMap[p.Id] = others;
                }
            }

            // Compute current balance lookup for approvals
            var balanceLookup = await db.LeaveBalances
                .Where(b => items.Select(i => i.UserId).Contains(b.UserId))
                .ToListAsync();

            return Results.Ok(items.Select(r =>
            {
                var bal = balanceLookup.FirstOrDefault(b => b.UserId == r.UserId && b.LeaveTypeId == r.LeaveTypeId && b.Year == r.StartDate.Year);
                return MapRequest(r, overlapMap.GetValueOrDefault(r.Id), bal?.AvailableDays);
            }));
        });

        // Get single request detail with breakdown & audit history
        group.MapGet("/requests/{id:int}", async (int id, HttpContext http, LeaveFlowDbContext db) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();

            var req = await db.LeaveRequests
                .Include(r => r.User).ThenInclude(u => u!.Department)
                .Include(r => r.LeaveType)
                .Include(r => r.Approver)
                .Include(r => r.HandoverToUser)
                .FirstOrDefaultAsync(r => r.Id == id);
            if (req == null) return Results.NotFound();

            var canView = req.UserId == meId || meRole == UserRole.HRAdmin || await IsManagerOrDelegateOf(db, meId, req.UserId);
            if (!canView) return Results.Forbid();

            var settings = await db.CompanySettings.FirstOrDefaultAsync();
            var workDays = LeaveCalculator.ParseWorkingDays(settings?.WorkingDaysCsv);
            var holidayMap = await db.PublicHolidays
                .Where(h => h.Date >= req.StartDate && h.Date <= req.EndDate)
                .ToDictionaryAsync(h => h.Date, h => h.Name);

            var breakdown = LeaveCalculator.GetDayBreakdown(req.StartDate, req.EndDate, req.HalfDayMode, workDays, holidayMap);

            var teamOverlaps = await db.LeaveRequests
                .Include(r => r.User)
                .Where(r => r.Id != req.Id
                            && r.User != null && req.User != null && r.User.DepartmentId == req.User.DepartmentId && req.User.DepartmentId != null
                            && (r.Status == LeaveStatus.Approved || r.Status == LeaveStatus.Pending)
                            && r.StartDate <= req.EndDate && r.EndDate >= req.StartDate)
                .Select(r => new { employeeName = r.User!.FullName, r.StartDate, r.EndDate, status = r.Status.ToString() })
                .ToListAsync();

            var history = await db.AuditLogs
                .Where(a => a.EntityType == "LeaveRequest" && a.EntityId == req.RequestNumber)
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => new { a.ActorName, a.Action, a.Details, a.CreatedAt })
                .ToListAsync();

            var bal = await db.LeaveBalances.FirstOrDefaultAsync(b => b.UserId == req.UserId && b.LeaveTypeId == req.LeaveTypeId && b.Year == req.StartDate.Year);

            return Results.Ok(new
            {
                request = MapRequest(req, teamOverlaps.Select(o => $"{o.employeeName} ({o.status})").ToList(), bal?.AvailableDays),
                breakdown,
                teamOverlaps,
                history
            });
        });

        // Create leave request (Draft or Pending)
        group.MapPost("/requests", async (CreateLeaveRequestDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var userId = http.User.GetUserId();
            var user = await db.Users.Include(u => u.Manager).FirstOrDefaultAsync(u => u.Id == userId);
            if (user == null) return Results.Unauthorized();

            if (dto.EndDate < dto.StartDate)
                return Results.BadRequest(new { message = "End date cannot be earlier than start date." });
            if (dto.HalfDayMode != HalfDayMode.None && dto.StartDate != dto.EndDate)
                return Results.BadRequest(new { message = "Half-day leave can only be requested for a single date." });

            var lt = await db.LeaveTypes.FindAsync(dto.LeaveTypeId);
            if (lt == null || !lt.IsActive)
                return Results.BadRequest(new { message = "Selected leave type is unavailable." });
            if (dto.HalfDayMode != HalfDayMode.None && !lt.AllowsHalfDay)
                return Results.BadRequest(new { message = $"{lt.Name} does not allow half-day requests." });

            var settings = await db.CompanySettings.FirstOrDefaultAsync();
            var workDays = LeaveCalculator.ParseWorkingDays(settings?.WorkingDaysCsv);
            var holidays = await db.PublicHolidays
                .Where(h => h.Date >= dto.StartDate && h.Date <= dto.EndDate)
                .Select(h => h.Date)
                .ToHashSetAsync();

            var totalDays = LeaveCalculator.CalculateWorkingDays(dto.StartDate, dto.EndDate, dto.HalfDayMode, workDays, holidays);
            if (totalDays <= 0)
                return Results.BadRequest(new { message = "The selected date range contains no working days." });

            if (!dto.SaveAsDraft)
            {
                // Check blocked blackout period
                var blocked = await db.BlackoutPeriods
                    .FirstOrDefaultAsync(b => b.BlockSubmissions && b.StartDate <= dto.EndDate && b.EndDate >= dto.StartDate && (b.DepartmentId == null || b.DepartmentId == user.DepartmentId));
                if (blocked != null)
                    return Results.BadRequest(new { message = $"Dates fall within blocked period: {blocked.Name}. {blocked.Reason}" });

                // Check own overlap
                var overlap = await db.LeaveRequests.AnyAsync(r =>
                    r.UserId == userId
                    && (r.Status == LeaveStatus.Pending || r.Status == LeaveStatus.Approved)
                    && r.StartDate <= dto.EndDate && r.EndDate >= dto.StartDate);
                if (overlap)
                    return Results.Conflict(new { message = "You already have a pending or approved leave request overlapping these dates." });
            }

            // Ensure balance
            var year = dto.StartDate.Year;
            await EnsureBalancesExist(db, userId, year);
            var bal = await db.LeaveBalances.FirstOrDefaultAsync(b => b.UserId == userId && b.LeaveTypeId == lt.Id && b.Year == year);

            if (!dto.SaveAsDraft && lt.DeductsFromBalance && !lt.AllowsNegativeBalance && bal != null && totalDays > bal.AvailableDays)
                return Results.BadRequest(new { message = $"Insufficient {lt.Name} balance. Available: {bal.AvailableDays:0.#} day(s), Requested: {totalDays:0.#} day(s)." });

            var reqStatus = dto.SaveAsDraft ? LeaveStatus.Draft : (lt.RequiresApproval ? LeaveStatus.Pending : LeaveStatus.Approved);
            var seq = await db.LeaveRequests.CountAsync(r => r.StartDate.Year == year) + 1;
            var reqNum = $"LV-{year}-{seq:D4}";
            while (await db.LeaveRequests.AnyAsync(r => r.RequestNumber == reqNum))
            {
                seq++;
                reqNum = $"LV-{year}-{seq:D4}";
            }

            var req = new LeaveRequest
            {
                RequestNumber = reqNum,
                UserId = userId,
                LeaveTypeId = lt.Id,
                StartDate = dto.StartDate,
                EndDate = dto.EndDate,
                HalfDayMode = dto.HalfDayMode,
                TotalDays = totalDays,
                Reason = string.IsNullOrWhiteSpace(dto.Reason) ? "Personal leave" : dto.Reason.Trim(),
                HandoverToUserId = dto.HandoverToUserId,
                HandoverNotes = dto.HandoverNotes?.Trim(),
                Status = reqStatus,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            db.LeaveRequests.Add(req);
            await db.SaveChangesAsync();

            if (!dto.SaveAsDraft && lt.DeductsFromBalance && bal != null)
            {
                if (reqStatus == LeaveStatus.Approved)
                {
                    bal.UsedDays += totalDays;
                    db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                    {
                        UserId = userId, LeaveTypeId = lt.Id, Year = year,
                        TransactionType = BalanceTransactionType.Approved,
                        DaysDelta = -totalDays,
                        Reason = $"Auto-approved {req.RequestNumber}",
                        LeaveRequestId = req.Id, ActorUserId = userId, ActorName = user.FullName
                    });
                }
                else
                {
                    bal.PendingDays += totalDays;
                    db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                    {
                        UserId = userId, LeaveTypeId = lt.Id, Year = year,
                        TransactionType = BalanceTransactionType.Submitted,
                        DaysDelta = -totalDays,
                        Reason = $"Submitted {req.RequestNumber}",
                        LeaveRequestId = req.Id, ActorUserId = userId, ActorName = user.FullName
                    });
                }
                bal.UpdatedAt = DateTime.UtcNow;
            }

            audit.Add(userId, user.FullName, dto.SaveAsDraft ? "LEAVE_DRAFT_SAVED" : "LEAVE_SUBMITTED", "LeaveRequest", req.RequestNumber,
                $"{lt.Name}: {req.StartDate:yyyy-MM-dd} to {req.EndDate:yyyy-MM-dd} ({totalDays:0.#} days)");

            if (reqStatus == LeaveStatus.Pending)
            {
                var recipients = new HashSet<int>();
                if (user.ManagerId.HasValue) recipients.Add(user.ManagerId.Value);
                // Active delegates
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                var delegates = await db.ApprovalDelegations
                    .Where(d => d.IsActive && user.ManagerId.HasValue && d.DelegatorId == user.ManagerId.Value && d.StartDate <= today && d.EndDate >= today)
                    .Select(d => d.DelegateId)
                    .ToListAsync();
                foreach (var did in delegates) recipients.Add(did);

                if (recipients.Count == 0)
                {
                    var admins = await db.Users.Where(u => u.Role == UserRole.HRAdmin && u.IsActive && u.Id != userId).Select(u => u.Id).ToListAsync();
                    foreach (var aid in admins) recipients.Add(aid);
                }

                foreach (var rid in recipients)
                {
                    audit.Notify(rid, "New Leave Request Pending",
                        $"{user.FullName} requested {totalDays:0.#} day(s) of {lt.Name} ({req.StartDate:dd MMM} - {req.EndDate:dd MMM}).",
                        "warning", "LeaveRequest", req.Id);
                }

                if (dto.HandoverToUserId.HasValue)
                {
                    audit.Notify(dto.HandoverToUserId.Value, "Handover Listed",
                        $"{user.FullName} listed you as handover contact for {req.StartDate:dd MMM} - {req.EndDate:dd MMM}.",
                        "info", "LeaveRequest", req.Id);
                }
            }

            await db.SaveChangesAsync();

            await db.Entry(req).Reference(r => r.User).LoadAsync();
            if (req.User != null) await db.Entry(req.User).Reference(u => u.Department).LoadAsync();
            await db.Entry(req).Reference(r => r.LeaveType).LoadAsync();
            await db.Entry(req).Reference(r => r.HandoverToUser).LoadAsync();

            return Results.Created($"/api/leave/requests/{req.Id}", MapRequest(req, null, bal?.AvailableDays));
        });

        // Submit an existing Draft
        group.MapPost("/requests/{id:int}/submit", async (int id, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var userId = http.User.GetUserId();
            var req = await db.LeaveRequests.Include(r => r.LeaveType).Include(r => r.User).FirstOrDefaultAsync(r => r.Id == id);
            if (req == null) return Results.NotFound();
            if (req.UserId != userId) return Results.Forbid();
            if (req.Status != LeaveStatus.Draft) return Results.BadRequest(new { message = "Only draft requests can be submitted." });

            await EnsureBalancesExist(db, userId, req.StartDate.Year);
            var bal = await db.LeaveBalances.FirstOrDefaultAsync(b => b.UserId == userId && b.LeaveTypeId == req.LeaveTypeId && b.Year == req.StartDate.Year);
            if (req.LeaveType!.DeductsFromBalance && !req.LeaveType.AllowsNegativeBalance && bal != null && req.TotalDays > bal.AvailableDays)
                return Results.BadRequest(new { message = $"Insufficient balance. Available: {bal.AvailableDays:0.#} day(s)." });

            req.Status = LeaveStatus.Pending;
            req.UpdatedAt = DateTime.UtcNow;
            if (req.LeaveType.DeductsFromBalance && bal != null)
            {
                bal.PendingDays += req.TotalDays;
                bal.UpdatedAt = DateTime.UtcNow;
            }
            if (req.User?.ManagerId != null)
            {
                audit.Notify(req.User.ManagerId.Value, "New Leave Request Pending",
                    $"{req.User.FullName} submitted {req.RequestNumber} ({req.TotalDays:0.#} days).", "warning", "LeaveRequest", req.Id);
            }
            audit.Add(userId, req.User?.FullName ?? "", "LEAVE_SUBMITTED", "LeaveRequest", req.RequestNumber, "Submitted from draft");
            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Leave request submitted for approval." });
        });

        // Upload supporting attachment (e.g. medical certificate)
        group.MapPost("/requests/{id:int}/attachment", async (int id, HttpRequest httpReq, HttpContext http, LeaveFlowDbContext db, IWebHostEnvironment env, AuditService audit) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var req = await db.LeaveRequests.Include(r => r.User).FirstOrDefaultAsync(r => r.Id == id);
            if (req == null) return Results.NotFound();
            if (req.UserId != meId && meRole != UserRole.HRAdmin) return Results.Forbid();

            var form = await httpReq.ReadFormAsync();
            var file = form.Files.FirstOrDefault();
            if (file == null || file.Length == 0)
                return Results.BadRequest(new { message = "No file uploaded." });
            if (file.Length > MaxAttachmentBytes)
                return Results.BadRequest(new { message = "File exceeds 5 MB limit." });

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext))
                return Results.BadRequest(new { message = "Allowed formats: PDF, PNG, JPG, JPEG, WEBP." });

            var uploadDir = Path.Combine(env.ContentRootPath, "App_Data", "uploads");
            Directory.CreateDirectory(uploadDir);
            var storedName = $"{Guid.NewGuid():N}{ext}";
            var fullPath = Path.Combine(uploadDir, storedName);

            await using (var fs = File.Create(fullPath))
                await file.CopyToAsync(fs);

            // Remove previous file if replaced
            if (!string.IsNullOrEmpty(req.AttachmentStoredName))
            {
                var oldPath = Path.Combine(uploadDir, Path.GetFileName(req.AttachmentStoredName));
                if (File.Exists(oldPath)) File.Delete(oldPath);
            }

            req.AttachmentFileName = Path.GetFileName(file.FileName);
            req.AttachmentStoredName = storedName;
            req.AttachmentContentType = file.ContentType;
            req.AttachmentSize = file.Length;
            req.UpdatedAt = DateTime.UtcNow;

            audit.Add(meId, req.User?.FullName ?? "", "ATTACHMENT_UPLOADED", "LeaveRequest", req.RequestNumber, $"Uploaded {req.AttachmentFileName}");
            await db.SaveChangesAsync();

            return Results.Ok(new { fileName = req.AttachmentFileName, size = req.AttachmentSize });
        });

        // Authorized attachment download
        group.MapGet("/requests/{id:int}/attachment", async (int id, HttpContext http, LeaveFlowDbContext db, IWebHostEnvironment env) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var req = await db.LeaveRequests.FindAsync(id);
            if (req == null || string.IsNullOrEmpty(req.AttachmentStoredName)) return Results.NotFound();

            var canView = req.UserId == meId || meRole == UserRole.HRAdmin || await IsManagerOrDelegateOf(db, meId, req.UserId);
            if (!canView) return Results.Forbid();

            var fullPath = Path.Combine(env.ContentRootPath, "App_Data", "uploads", Path.GetFileName(req.AttachmentStoredName));
            if (!File.Exists(fullPath)) return Results.NotFound();

            return Results.File(fullPath, req.AttachmentContentType ?? "application/octet-stream", req.AttachmentFileName ?? "attachment");
        });

        // Approve a request
        group.MapPost("/requests/{id:int}/approve", async (int id, DecisionDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var result = await ProcessDecision(id, true, dto.Comment, http, db, audit);
            return result;
        });

        // Reject a request
        group.MapPost("/requests/{id:int}/reject", async (int id, DecisionDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Comment))
                return Results.BadRequest(new { message = "Please provide a reason when rejecting a leave request." });
            var result = await ProcessDecision(id, false, dto.Comment, http, db, audit);
            return result;
        });

        // Bulk approve
        group.MapPost("/requests/bulk-approve", async (BulkApproveDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            int approved = 0;
            var errors = new List<string>();
            foreach (var id in dto.RequestIds.Distinct())
            {
                var r = await ProcessDecision(id, true, dto.Comment ?? "Bulk approved", http, db, audit);
                if (r is Microsoft.AspNetCore.Http.HttpResults.Ok<object>) approved++;
                else errors.Add($"Request #{id} could not be approved.");
            }
            return Results.Ok(new { approvedCount = approved, errors });
        });

        // Withdraw pending or Cancel approved / Draft delete
        group.MapPost("/requests/{id:int}/cancel", async (int id, CancelLeaveDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var me = await db.Users.FindAsync(meId);
            if (me == null) return Results.Unauthorized();

            var req = await db.LeaveRequests.Include(r => r.LeaveType).Include(r => r.User).FirstOrDefaultAsync(r => r.Id == id);
            if (req == null) return Results.NotFound();

            if (req.UserId != meId && meRole != UserRole.HRAdmin)
                return Results.Forbid();

            if (req.Status is LeaveStatus.Rejected or LeaveStatus.Cancelled or LeaveStatus.Withdrawn)
                return Results.BadRequest(new { message = $"Cannot cancel a request that is already {req.Status}." });

            var prevStatus = req.Status;
            var bal = await db.LeaveBalances.FirstOrDefaultAsync(b => b.UserId == req.UserId && b.LeaveTypeId == req.LeaveTypeId && b.Year == req.StartDate.Year);

            if (prevStatus == LeaveStatus.Pending)
            {
                req.Status = LeaveStatus.Withdrawn;
                if (req.LeaveType!.DeductsFromBalance && bal != null)
                {
                    bal.PendingDays = Math.Max(0, bal.PendingDays - req.TotalDays);
                    bal.UpdatedAt = DateTime.UtcNow;
                }
            }
            else if (prevStatus == LeaveStatus.Approved)
            {
                if (req.EndDate < DateOnly.FromDateTime(DateTime.UtcNow) && meRole != UserRole.HRAdmin)
                    return Results.BadRequest(new { message = "Past approved leave can only be cancelled by HR Admin." });

                req.Status = LeaveStatus.Cancelled;
                if (req.LeaveType!.DeductsFromBalance && bal != null)
                {
                    bal.UsedDays = Math.Max(0, bal.UsedDays - req.TotalDays);
                    bal.UpdatedAt = DateTime.UtcNow;
                    db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                    {
                        UserId = req.UserId, LeaveTypeId = req.LeaveTypeId, Year = req.StartDate.Year,
                        TransactionType = BalanceTransactionType.Cancelled,
                        DaysDelta = req.TotalDays,
                        Reason = $"Cancelled {req.RequestNumber}: {dto.Reason}",
                        LeaveRequestId = req.Id, ActorUserId = meId, ActorName = me.FullName
                    });
                }
            }
            else if (prevStatus == LeaveStatus.Draft)
            {
                req.Status = LeaveStatus.Cancelled;
            }

            req.CancellationReason = dto.Reason?.Trim();
            req.CancelledAt = DateTime.UtcNow;
            req.UpdatedAt = DateTime.UtcNow;

            audit.Add(meId, me.FullName, prevStatus == LeaveStatus.Pending ? "LEAVE_WITHDRAWN" : "LEAVE_CANCELLED",
                "LeaveRequest", req.RequestNumber, dto.Reason ?? "Cancelled by user");

            if (req.User?.ManagerId != null && prevStatus == LeaveStatus.Approved)
            {
                audit.Notify(req.User.ManagerId.Value, "Approved Leave Cancelled",
                    $"{req.User.FullName} cancelled {req.RequestNumber} ({req.StartDate:dd MMM} - {req.EndDate:dd MMM}).",
                    "info", "LeaveRequest", req.Id);
            }

            await db.SaveChangesAsync();
            return Results.Ok(new { message = prevStatus == LeaveStatus.Pending ? "Request withdrawn." : "Leave cancelled and balance restored." });
        });

        // Approval Delegations
        group.MapGet("/delegations", async (HttpContext http, LeaveFlowDbContext db) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var q = db.ApprovalDelegations.Include(d => d.Delegator).Include(d => d.Delegate).AsQueryable();
            if (meRole != UserRole.HRAdmin)
                q = q.Where(d => d.DelegatorId == meId || d.DelegateId == meId);

            var list = await q.OrderByDescending(d => d.StartDate).Select(d => new
            {
                id = d.Id,
                delegatorId = d.DelegatorId,
                delegatorName = d.Delegator != null ? d.Delegator.FullName : "",
                delegateId = d.DelegateId,
                delegateName = d.Delegate != null ? d.Delegate.FullName : "",
                startDate = d.StartDate.ToString("yyyy-MM-dd"),
                endDate = d.EndDate.ToString("yyyy-MM-dd"),
                reason = d.Reason,
                isActive = d.IsActive
            }).ToListAsync();
            return Results.Ok(list);
        });

        group.MapPost("/delegations", async (DelegationDto dto, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            if (meRole == UserRole.Employee) return Results.Forbid();
            if (dto.EndDate < dto.StartDate) return Results.BadRequest(new { message = "End date must be on or after start date." });
            if (dto.DelegateId == meId) return Results.BadRequest(new { message = "Cannot delegate approvals to yourself." });

            var me = await db.Users.FindAsync(meId);
            var del = new ApprovalDelegation
            {
                DelegatorId = meId,
                DelegateId = dto.DelegateId,
                StartDate = dto.StartDate,
                EndDate = dto.EndDate,
                Reason = dto.Reason?.Trim(),
                IsActive = true
            };
            db.ApprovalDelegations.Add(del);
            audit.Notify(dto.DelegateId, "Approval Authority Delegated",
                $"{me?.FullName} delegated leave approvals to you from {dto.StartDate:dd MMM} to {dto.EndDate:dd MMM}.", "info");
            audit.Add(meId, me?.FullName ?? "", "DELEGATION_CREATED", "Delegation", null, $"Delegated approvals to user #{dto.DelegateId}");
            await db.SaveChangesAsync();
            return Results.Ok(del);
        });

        group.MapDelete("/delegations/{id:int}", async (int id, HttpContext http, LeaveFlowDbContext db) =>
        {
            var meId = http.User.GetUserId();
            var meRole = http.User.GetUserRole();
            var del = await db.ApprovalDelegations.FindAsync(id);
            if (del == null) return Results.NotFound();
            if (del.DelegatorId != meId && meRole != UserRole.HRAdmin) return Results.Forbid();
            del.IsActive = false;
            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Delegation revoked." });
        });
    }

    private static async Task<IResult> ProcessDecision(int id, bool approve, string? comment, HttpContext http, LeaveFlowDbContext db, AuditService audit)
    {
        var meId = http.User.GetUserId();
        var meRole = http.User.GetUserRole();
        var me = await db.Users.FindAsync(meId);
        if (me == null) return Results.Unauthorized();

        await using var tx = await db.Database.BeginTransactionAsync();
        var req = await db.LeaveRequests
            .Include(r => r.LeaveType)
            .Include(r => r.User)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (req == null) return Results.NotFound();

        if (req.UserId == meId && meRole != UserRole.HRAdmin)
            return Results.BadRequest(new { message = "You cannot approve or reject your own leave request." });

        var authorized = meRole == UserRole.HRAdmin || await IsManagerOrDelegateOf(db, meId, req.UserId);
        if (!authorized) return Results.Forbid();

        if (req.Status != LeaveStatus.Pending)
            return Results.Conflict(new { message = $"This request has already been processed ({req.Status})." });

        req.Status = approve ? LeaveStatus.Approved : LeaveStatus.Rejected;
        req.ApproverId = meId;
        req.ManagerComment = comment?.Trim();
        req.ReviewedAt = DateTime.UtcNow;
        req.UpdatedAt = DateTime.UtcNow;

        var bal = await db.LeaveBalances.FirstOrDefaultAsync(b => b.UserId == req.UserId && b.LeaveTypeId == req.LeaveTypeId && b.Year == req.StartDate.Year);
        if (req.LeaveType!.DeductsFromBalance && bal != null)
        {
            bal.PendingDays = Math.Max(0, bal.PendingDays - req.TotalDays);
            if (approve)
            {
                bal.UsedDays += req.TotalDays;
                db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                {
                    UserId = req.UserId, LeaveTypeId = req.LeaveTypeId, Year = req.StartDate.Year,
                    TransactionType = BalanceTransactionType.Approved,
                    DaysDelta = 0, // already deducted via pending; log state shift
                    Reason = $"Approved {req.RequestNumber} ({req.TotalDays:0.#} days moved Pending → Used)",
                    LeaveRequestId = req.Id, ActorUserId = meId, ActorName = me.FullName
                });
            }
            else
            {
                db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                {
                    UserId = req.UserId, LeaveTypeId = req.LeaveTypeId, Year = req.StartDate.Year,
                    TransactionType = BalanceTransactionType.Rejected,
                    DaysDelta = req.TotalDays,
                    Reason = $"Rejected {req.RequestNumber}: {comment}",
                    LeaveRequestId = req.Id, ActorUserId = meId, ActorName = me.FullName
                });
            }
            bal.UpdatedAt = DateTime.UtcNow;
        }

        audit.Add(meId, me.FullName, approve ? "LEAVE_APPROVED" : "LEAVE_REJECTED",
            "LeaveRequest", req.RequestNumber,
            $"{(approve ? "Approved" : "Rejected")} for {req.User?.FullName}. Comment: {comment ?? "—"}");

        audit.Notify(req.UserId,
            approve ? "Leave Request Approved" : "Leave Request Rejected",
            approve
                ? $"Your {req.LeaveType.Name} ({req.StartDate:dd MMM} - {req.EndDate:dd MMM}) was approved by {me.FullName}."
                : $"Your {req.LeaveType.Name} ({req.StartDate:dd MMM} - {req.EndDate:dd MMM}) was rejected by {me.FullName}. Reason: {comment}",
            approve ? "success" : "danger",
            "LeaveRequest", req.Id);

        await db.SaveChangesAsync();
        await tx.CommitAsync();

        return Results.Ok((object)new { message = approve ? "Request approved." : "Request rejected.", status = req.Status.ToString() });
    }

    public static async Task<bool> IsManagerOrDelegateOf(LeaveFlowDbContext db, int actorId, int targetUserId)
    {
        var target = await db.Users.FindAsync(targetUserId);
        if (target?.ManagerId == null) return false;
        if (target.ManagerId.Value == actorId) return true;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return await db.ApprovalDelegations.AnyAsync(d =>
            d.IsActive && d.DelegatorId == target.ManagerId.Value && d.DelegateId == actorId
            && d.StartDate <= today && d.EndDate >= today);
    }

    public static async Task EnsureBalancesExist(LeaveFlowDbContext db, int userId, int year)
    {
        var existingTypeIds = await db.LeaveBalances
            .Where(b => b.UserId == userId && b.Year == year)
            .Select(b => b.LeaveTypeId)
            .ToHashSetAsync();

        var missingTypes = await db.LeaveTypes
            .Where(t => t.IsActive && !existingTypeIds.Contains(t.Id))
            .ToListAsync();

        if (missingTypes.Count == 0) return;

        foreach (var lt in missingTypes)
        {
            db.LeaveBalances.Add(new LeaveBalance
            {
                UserId = userId,
                LeaveTypeId = lt.Id,
                Year = year,
                AllocatedDays = lt.DefaultDaysPerYear
            });
        }
        await db.SaveChangesAsync();
    }

    public static object MapRequest(LeaveRequest r, List<string>? overlaps, decimal? currentAvailable) => new
    {
        id = r.Id,
        requestNumber = r.RequestNumber,
        userId = r.UserId,
        employeeName = r.User?.FullName ?? "",
        employeeCode = r.User?.EmployeeCode ?? "",
        avatarColor = r.User?.AvatarColor ?? "#2563eb",
        departmentId = r.User?.DepartmentId,
        departmentName = r.User?.Department?.Name ?? "",
        leaveTypeId = r.LeaveTypeId,
        leaveTypeCode = r.LeaveType?.Code ?? "",
        leaveTypeName = r.LeaveType?.Name ?? "",
        leaveTypeColor = r.LeaveType?.Color ?? "#2563eb",
        isPaid = r.LeaveType?.IsPaid ?? true,
        startDate = r.StartDate.ToString("yyyy-MM-dd"),
        endDate = r.EndDate.ToString("yyyy-MM-dd"),
        halfDayMode = r.HalfDayMode.ToString(),
        totalDays = r.TotalDays,
        reason = r.Reason,
        handoverToUserId = r.HandoverToUserId,
        handoverToName = r.HandoverToUser?.FullName,
        handoverNotes = r.HandoverNotes,
        status = r.Status.ToString(),
        approverId = r.ApproverId,
        approverName = r.Approver?.FullName,
        managerComment = r.ManagerComment,
        reviewedAt = r.ReviewedAt,
        cancellationReason = r.CancellationReason,
        hasAttachment = !string.IsNullOrEmpty(r.AttachmentStoredName),
        attachmentFileName = r.AttachmentFileName,
        attachmentSize = r.AttachmentSize,
        teamOverlaps = overlaps ?? new List<string>(),
        currentAvailableBalance = currentAvailable,
        createdAt = r.CreatedAt
    };
}
