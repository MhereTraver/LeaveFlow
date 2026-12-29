using LeaveFlow.Models;
using Microsoft.EntityFrameworkCore;

namespace LeaveFlow.Data;

public class LeaveFlowDbContext : DbContext
{
    public LeaveFlowDbContext(DbContextOptions<LeaveFlowDbContext> options) : base(options) { }

    public DbSet<Department> Departments => Set<Department>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
    public DbSet<LeaveBalanceTransaction> LeaveBalanceTransactions => Set<LeaveBalanceTransaction>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();
    public DbSet<BlackoutPeriod> BlackoutPeriods => Set<BlackoutPeriod>();
    public DbSet<ApprovalDelegation> ApprovalDelegations => Set<ApprovalDelegation>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();
    public DbSet<AccrualRunLog> AccrualRunLogs => Set<AccrualRunLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Department>(e =>
        {
            e.HasIndex(d => d.Code).IsUnique();
            e.HasIndex(d => d.Name).IsUnique();
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.HasIndex(u => u.Email).IsUnique();
            e.HasIndex(u => u.EmployeeCode).IsUnique();
            e.HasOne(u => u.Department)
                .WithMany(d => d.Users)
                .HasForeignKey(u => u.DepartmentId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(u => u.Manager)
                .WithMany(m => m.DirectReports)
                .HasForeignKey(u => u.ManagerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<LeaveType>(e =>
        {
            e.HasIndex(t => t.Code).IsUnique();
        });

        modelBuilder.Entity<LeaveBalance>(e =>
        {
            e.HasIndex(b => new { b.UserId, b.LeaveTypeId, b.Year }).IsUnique();
            e.Ignore(b => b.TotalEntitled);
            e.Ignore(b => b.AvailableDays);
            e.HasOne(b => b.User)
                .WithMany()
                .HasForeignKey(b => b.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(b => b.LeaveType)
                .WithMany()
                .HasForeignKey(b => b.LeaveTypeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LeaveBalanceTransaction>(e =>
        {
            e.HasIndex(t => new { t.UserId, t.LeaveTypeId, t.Year });
            e.HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(t => t.LeaveType)
                .WithMany()
                .HasForeignKey(t => t.LeaveTypeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LeaveRequest>(e =>
        {
            e.HasIndex(r => r.RequestNumber).IsUnique();
            e.HasIndex(r => new { r.UserId, r.Status });
            e.HasIndex(r => new { r.StartDate, r.EndDate });
            e.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.LeaveType)
                .WithMany()
                .HasForeignKey(r => r.LeaveTypeId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Approver)
                .WithMany()
                .HasForeignKey(r => r.ApproverId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(r => r.HandoverToUser)
                .WithMany()
                .HasForeignKey(r => r.HandoverToUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PublicHoliday>(e =>
        {
            e.HasIndex(h => h.Date);
        });

        modelBuilder.Entity<ApprovalDelegation>(e =>
        {
            e.HasOne(d => d.Delegator)
                .WithMany()
                .HasForeignKey(d => d.DelegatorId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(d => d.Delegate)
                .WithMany()
                .HasForeignKey(d => d.DelegateId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Notification>(e =>
        {
            e.HasIndex(n => new { n.UserId, n.IsRead });
            e.HasOne(n => n.User)
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.HasIndex(a => a.CreatedAt);
            e.HasIndex(a => a.Action);
        });
    }
}
