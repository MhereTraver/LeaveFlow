using LeaveFlow.Data;
using LeaveFlow.Models;
using LeaveFlow.Services;
using Microsoft.EntityFrameworkCore;

namespace LeaveFlow.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapGet("/config", async (LeaveFlowDbContext db) =>
        {
            var settings = await db.CompanySettings.FirstOrDefaultAsync();
            return Results.Ok(new
            {
                companyName = settings?.CompanyName ?? "LeaveFlow",
                allowSelfRegistration = settings?.AllowSelfRegistration ?? true,
                countryPreset = settings?.CountryPreset ?? "ZA",
                workingDaysCsv = settings?.WorkingDaysCsv ?? "1,2,3,4,5"
            });
        }).AllowAnonymous();

        group.MapPost("/login", async (LoginRequest req, LeaveFlowDbContext db, JwtService jwt, AuditService audit, HttpContext http) =>
        {
            var email = (req.Email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(req.Password))
                return Results.BadRequest(new { message = "Email and password are required." });

            var user = await db.Users
                .Include(u => u.Department)
                .Include(u => u.Manager)
                .FirstOrDefaultAsync(u => u.Email.ToLower() == email);

            if (user == null || !user.IsActive || !PasswordHasher.VerifyPassword(req.Password, user.PasswordHash, user.PasswordSalt))
                return Results.Unauthorized();

            user.LastLoginAt = DateTime.UtcNow;
            audit.Add(user.Id, user.FullName, "LOGIN", "User", user.Id.ToString(), $"Signed in ({user.Role})", http.Connection.RemoteIpAddress?.ToString());
            await db.SaveChangesAsync();

            var (token, expiresAt) = jwt.GenerateToken(user);
            http.Response.Cookies.Append("leaveflow_token", token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = http.Request.IsHttps,
                Expires = expiresAt
            });

            return Results.Ok(new { token, expiresAt, user = MapUser(user) });
        }).AllowAnonymous();

        group.MapPost("/register", async (RegisterRequest req, LeaveFlowDbContext db, JwtService jwt, AuditService audit, HttpContext http) =>
        {
            var settings = await db.CompanySettings.FirstOrDefaultAsync();
            if (settings != null && !settings.AllowSelfRegistration)
                return Results.BadRequest(new { message = "Self-registration is disabled by your administrator." });

            var email = (req.Email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(req.FullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(req.Password))
                return Results.BadRequest(new { message = "Full name, email, and password are required." });

            if (req.Password.Length < 8)
                return Results.BadRequest(new { message = "Password must be at least 8 characters." });

            if (await db.Users.AnyAsync(u => u.Email.ToLower() == email))
                return Results.Conflict(new { message = "An account with that email already exists." });

            var (hash, salt) = PasswordHasher.HashPassword(req.Password);
            var count = await db.Users.CountAsync();
            var palette = new[] { "#2563eb", "#0891b2", "#7c3aed", "#059669", "#d97706", "#db2777", "#4f46e5" };
            var user = new AppUser
            {
                EmployeeCode = $"EMP-{count + 1:D3}",
                FullName = req.FullName.Trim(),
                Email = email,
                PasswordHash = hash,
                PasswordSalt = salt,
                Role = UserRole.Employee,
                JobTitle = string.IsNullOrWhiteSpace(req.JobTitle) ? "Team Member" : req.JobTitle.Trim(),
                Phone = req.Phone?.Trim(),
                DepartmentId = settings?.DefaultDepartmentId,
                ManagerId = settings?.DefaultManagerId,
                AvatarColor = palette[count % palette.Length],
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                IsActive = true,
                LastLoginAt = DateTime.UtcNow
            };

            db.Users.Add(user);
            await db.SaveChangesAsync();

            // Provision current year leave balances
            var year = DateTime.UtcNow.Year;
            var types = await db.LeaveTypes.Where(t => t.IsActive).ToListAsync();
            foreach (var lt in types)
            {
                db.LeaveBalances.Add(new LeaveBalance
                {
                    UserId = user.Id,
                    LeaveTypeId = lt.Id,
                    Year = year,
                    AllocatedDays = lt.DefaultDaysPerYear
                });
                if (lt.DefaultDaysPerYear > 0)
                {
                    db.LeaveBalanceTransactions.Add(new LeaveBalanceTransaction
                    {
                        UserId = user.Id,
                        LeaveTypeId = lt.Id,
                        Year = year,
                        TransactionType = BalanceTransactionType.Allocation,
                        DaysDelta = lt.DefaultDaysPerYear,
                        Reason = $"Initial {year} allocation on registration",
                        ActorUserId = user.Id,
                        ActorName = user.FullName
                    });
                }
            }

            audit.Add(user.Id, user.FullName, "USER_REGISTERED", "User", user.Id.ToString(), $"Self-registered {user.Email}", http.Connection.RemoteIpAddress?.ToString());
            await db.SaveChangesAsync();

            await db.Entry(user).Reference(u => u.Department).LoadAsync();
            await db.Entry(user).Reference(u => u.Manager).LoadAsync();

            var (token, expiresAt) = jwt.GenerateToken(user);
            http.Response.Cookies.Append("leaveflow_token", token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = http.Request.IsHttps,
                Expires = expiresAt
            });

            return Results.Ok(new { token, expiresAt, user = MapUser(user) });
        }).AllowAnonymous();

        group.MapPost("/logout", (HttpContext http) =>
        {
            http.Response.Cookies.Delete("leaveflow_token");
            return Results.Ok(new { message = "Signed out." });
        }).AllowAnonymous();

        group.MapGet("/me", async (HttpContext http, LeaveFlowDbContext db) =>
        {
            var userId = http.User.GetUserId();
            var user = await db.Users
                .Include(u => u.Department)
                .Include(u => u.Manager)
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null || !user.IsActive) return Results.Unauthorized();
            var unread = await db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead);
            var pendingApprovals = await GetPendingApprovalCountForUser(db, user);
            return Results.Ok(new { user = MapUser(user), unreadNotifications = unread, pendingApprovals });
        }).RequireAuthorization();

        group.MapPut("/profile", async (UpdateProfileRequest req, HttpContext http, LeaveFlowDbContext db) =>
        {
            var userId = http.User.GetUserId();
            var user = await db.Users.Include(u => u.Department).Include(u => u.Manager).FirstOrDefaultAsync(u => u.Id == userId);
            if (user == null) return Results.NotFound();

            if (!string.IsNullOrWhiteSpace(req.FullName)) user.FullName = req.FullName.Trim();
            user.Phone = req.Phone?.Trim();
            if (!string.IsNullOrWhiteSpace(req.JobTitle)) user.JobTitle = req.JobTitle.Trim();
            if (req.PreferredTheme is "light" or "dark") user.PreferredTheme = req.PreferredTheme;

            await db.SaveChangesAsync();
            return Results.Ok(new { user = MapUser(user) });
        }).RequireAuthorization();

        group.MapPost("/change-password", async (ChangePasswordRequest req, HttpContext http, LeaveFlowDbContext db, AuditService audit) =>
        {
            var userId = http.User.GetUserId();
            var user = await db.Users.FindAsync(userId);
            if (user == null) return Results.NotFound();

            if (!PasswordHasher.VerifyPassword(req.CurrentPassword, user.PasswordHash, user.PasswordSalt))
                return Results.BadRequest(new { message = "Current password is incorrect." });

            if (string.IsNullOrWhiteSpace(req.NewPassword) || req.NewPassword.Length < 8)
                return Results.BadRequest(new { message = "New password must be at least 8 characters." });

            var (hash, salt) = PasswordHasher.HashPassword(req.NewPassword);
            user.PasswordHash = hash;
            user.PasswordSalt = salt;
            audit.Add(user.Id, user.FullName, "PASSWORD_CHANGED", "User", user.Id.ToString(), "User changed own password");
            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Password updated successfully." });
        }).RequireAuthorization();
    }

    public static object MapUser(AppUser u) => new
    {
        id = u.Id,
        employeeCode = u.EmployeeCode,
        fullName = u.FullName,
        email = u.Email,
        role = u.Role.ToString(),
        jobTitle = u.JobTitle,
        phone = u.Phone,
        employmentType = u.EmploymentType,
        startDate = u.StartDate.ToString("yyyy-MM-dd"),
        isActive = u.IsActive,
        preferredTheme = u.PreferredTheme,
        avatarColor = u.AvatarColor,
        departmentId = u.DepartmentId,
        departmentName = u.Department?.Name,
        managerId = u.ManagerId,
        managerName = u.Manager?.FullName,
        lastLoginAt = u.LastLoginAt
    };

    public static async Task<int> GetPendingApprovalCountForUser(LeaveFlowDbContext db, AppUser user)
    {
        if (user.Role == UserRole.HRAdmin)
            return await db.LeaveRequests.CountAsync(r => r.Status == LeaveStatus.Pending);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var delegatedFromIds = await db.ApprovalDelegations
            .Where(d => d.IsActive && d.DelegateId == user.Id && d.StartDate <= today && d.EndDate >= today)
            .Select(d => d.DelegatorId)
            .ToListAsync();

        var managedIds = await db.Users
            .Where(u => u.ManagerId == user.Id || (u.ManagerId.HasValue && delegatedFromIds.Contains(u.ManagerId.Value)))
            .Select(u => u.Id)
            .ToListAsync();

        return await db.LeaveRequests.CountAsync(r => r.Status == LeaveStatus.Pending && managedIds.Contains(r.UserId));
    }
}
