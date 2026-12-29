using System.Text.Json;
using System.Text.Json.Serialization;
using LeaveFlow.Data;
using LeaveFlow.Endpoints;
using LeaveFlow.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Ensure App_Data exists for zero-config SQLite database & uploads
var appDataDir = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
Directory.CreateDirectory(appDataDir);
Directory.CreateDirectory(Path.Combine(appDataDir, "uploads"));

var connStr = builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=App_Data/leaveflow.db";
builder.Services.AddDbContext<LeaveFlowDbContext>(options => options.UseSqlite(connStr));

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var jwtService = new JwtService(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(jwtService);
builder.Services.AddScoped<AuditService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtService.Issuer,
            ValidAudience = jwtService.Audience,
            IssuerSigningKey = jwtService.GetSigningKey(),
            ClockSkew = TimeSpan.FromMinutes(2)
        };
        // Support cookie auth for browser file downloads (CSV/ICS/backup/attachments)
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (string.IsNullOrEmpty(context.Token) && context.Request.Cookies.TryGetValue("leaveflow_token", out var cookieToken))
                {
                    context.Token = cookieToken;
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

// Initialize & seed SQLite DB on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LeaveFlowDbContext>();
    await DbSeeder.SeedAsync(db);
}

// Clean error handler for API requests
app.UseExceptionHandler(errApp =>
{
    errApp.Run(async context =>
    {
        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { message = "An unexpected server error occurred." });
    });
});

// Basic security headers
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

// Health check for free-tier cloud platforms (Render/Fly.io/Railway)
app.MapGet("/api/health", () => Results.Ok(new { status = "healthy", time = DateTime.UtcNow })).AllowAnonymous();

app.MapAuthEndpoints();
app.MapLeaveEndpoints();
app.MapCalendarAndReportsEndpoints();
app.MapAdminEndpoints();

// SPA fallback for client-side routes
app.MapFallback(async context =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.StatusCode = 404;
        await context.Response.WriteAsJsonAsync(new { message = "Endpoint not found." });
        return;
    }
    var index = Path.Combine(app.Environment.WebRootPath, "index.html");
    if (File.Exists(index))
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(index);
    }
    else
    {
        context.Response.StatusCode = 404;
    }
});

app.Run();
