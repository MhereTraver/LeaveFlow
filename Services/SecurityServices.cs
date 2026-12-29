using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LeaveFlow.Data;
using LeaveFlow.Models;
using Microsoft.IdentityModel.Tokens;

namespace LeaveFlow.Services;

public static class PasswordHasher
{
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 100_000;

    public static (string Hash, string Salt) HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    public static bool VerifyPassword(string password, string storedHash, string storedSalt)
    {
        var salt = Convert.FromBase64String(storedSalt);
        var expected = Convert.FromBase64String(storedHash);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

public class JwtService
{
    private readonly string _secretKey;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _expiryHours;

    public JwtService(IConfiguration config, IWebHostEnvironment env)
    {
        _issuer = config["Jwt:Issuer"] ?? "LeaveFlow";
        _audience = config["Jwt:Audience"] ?? "LeaveFlowClients";
        _expiryHours = int.TryParse(config["Jwt:ExpiryHours"], out var h) ? h : 12;

        var configuredKey = config["Jwt:SecretKey"] ?? Environment.GetEnvironmentVariable("LEAVEFLOW_JWT_KEY");
        if (!string.IsNullOrWhiteSpace(configuredKey) && configuredKey.Length >= 32)
        {
            _secretKey = configuredKey;
        }
        else
        {
            var dataDir = Path.Combine(env.ContentRootPath, "App_Data");
            Directory.CreateDirectory(dataDir);
            var keyPath = Path.Combine(dataDir, "jwt.key");
            if (File.Exists(keyPath))
            {
                _secretKey = File.ReadAllText(keyPath).Trim();
            }
            else
            {
                _secretKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
                File.WriteAllText(keyPath, _secretKey);
            }
        }
    }

    public SymmetricSecurityKey GetSigningKey() => new(Encoding.UTF8.GetBytes(_secretKey));
    public string Issuer => _issuer;
    public string Audience => _audience;

    public (string Token, DateTime ExpiresAt) GenerateToken(AppUser user)
    {
        var expires = DateTime.UtcNow.AddHours(_expiryHours);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.Role.ToString()),
            new("employeeCode", user.EmployeeCode),
            new("deptId", user.DepartmentId?.ToString() ?? "")
        };

        var creds = new SigningCredentials(GetSigningKey(), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            expires: expires,
            signingCredentials: creds
        );

        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}

public static class CurrentUserExtensions
{
    public static int GetUserId(this ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue(ClaimTypes.NameIdentifier)
                  ?? user.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(raw, out var id) ? id : 0;
    }

    public static UserRole GetUserRole(this ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue(ClaimTypes.Role);
        return Enum.TryParse<UserRole>(raw, true, out var role) ? role : UserRole.Employee;
    }
}

public class AuditService
{
    private readonly LeaveFlowDbContext _db;

    public AuditService(LeaveFlowDbContext db) => _db = db;

    public void Add(int? actorId, string actorName, string action, string entityType, string? entityId, string details, string? ip = null)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actorId,
            ActorName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
            IpAddress = ip,
            CreatedAt = DateTime.UtcNow
        });
    }

    public void Notify(int userId, string title, string message, string type = "info", string? entityType = null, int? entityId = null)
    {
        _db.Notifications.Add(new Notification
        {
            UserId = userId,
            Title = title,
            Message = message,
            Type = type,
            RelatedEntityType = entityType,
            RelatedEntityId = entityId,
            IsRead = false,
            CreatedAt = DateTime.UtcNow
        });
    }
}
