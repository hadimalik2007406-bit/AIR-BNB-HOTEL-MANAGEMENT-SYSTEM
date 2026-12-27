using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Solene.Data;
using Solene.Models;
using Solene.Services;

// Keep the original DateTime behavior (UTC values stored in "timestamp" columns).
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);
// Private settings (email password) live here and are never committed or shared. See appsettings.Local.example.json.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<IUserRepository, SqlUserRepository>();
builder.Services.AddSingleton<IOtpRepository, SqlOtpRepository>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<IAuthService, AuthService>();
builder.Services.AddSingleton<IRoomRepository, SqlRoomRepository>();
builder.Services.AddSingleton<IRoomCatalog, RoomCatalogService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IBookingRepository, SqlBookingRepository>();
builder.Services.AddSingleton<IBookingService, BookingService>();
builder.Services.AddSingleton<IHospitalityRepository, SqlHospitalityRepository>();
builder.Services.AddSingleton<IHospitalityService, HospitalityService>();
builder.Services.AddSingleton<DbSeeder>();

// Cookie session. The browser never holds a role it can edit: the role lives inside the signed cookie.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "solene.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
        // APIs answer 401/403 as JSON-friendly status codes instead of redirecting to a login page.
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", p => p.RequireRole(nameof(UserRole.Admin)))
    .AddPolicy("Customer", p => p.RequireRole(nameof(UserRole.Customer)));

var app = builder.Build();
try { await app.Services.GetRequiredService<DbSeeder>().SeedAsync(); }
catch (Exception ex) { app.Logger.LogWarning(ex, "Database seeding skipped — update ConnectionStrings:Default in appsettings.Local.json."); }

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

// Turns ApiException into a clean JSON error the UI can show inline.
async Task<IResult> Run(Func<Task<object>> action)
{
    try { return Results.Ok(await action()); }
    catch (ApiException ex) { return Results.Json(new { error = ex.Message }, statusCode: ex.StatusCode); }
    catch (Npgsql.NpgsqlException ex)
    {
        app.Logger.LogError(ex, "Database error");
        return Results.Json(new { error = "Database connection failed. Set your real Supabase ConnectionStrings:Default in appsettings.Local.json." }, statusCode: 503);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Unhandled API error");
        return Results.Json(new { error = ex.Message }, statusCode: 500);
    }
}

/* ---------- Auth ---------- */
var auth = app.MapGroup("/api/auth");
auth.MapPost("/signup",      (IAuthService s, SignUpDto d)  => Run(async () => await s.SignUpAsync(d.Role, d.Name, d.Email, d.Phone, d.Password)));
auth.MapPost("/login",       (IAuthService s, LoginDto d)   => Run(async () => await s.LoginWithPasswordAsync(d.Role, d.Email, d.Password)));
auth.MapPost("/otp/request", (IAuthService s, RequestDto d) => Run(async () => await s.RequestCodeAsync(d.Role, d.Identifier)));
auth.MapPost("/otp/resend",  (IAuthService s, ChallengeDto d) => Run(async () => await s.ResendAsync(d.ChallengeId)));

// Verifying the code is what actually signs the person in (role-based session cookie).
auth.MapPost("/otp/verify", async (HttpContext http, IAuthService s, VerifyDto d) =>
{
    try
    {
        var r = await s.VerifyAsync(d.ChallengeId, d.Code);
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, r.Id.ToString()),
            new Claim(ClaimTypes.Name, r.FullName),
            new Claim(ClaimTypes.Email, r.Email),
            new Claim(ClaimTypes.Role, r.Role),
            new Claim("workspace", r.Workspace),
            new Claim("home", r.HomeRoute)
        }, CookieAuthenticationDefaults.AuthenticationScheme);

        await http.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties
        {
            IsPersistent = d.Keep,
            ExpiresUtc = d.Keep ? DateTimeOffset.UtcNow.AddDays(30) : null
        });
        return Results.Ok(new SessionDto(r.FullName, r.Role, r.Workspace, r.HomeRoute));
    }
    catch (ApiException ex) { return Results.Json(new { error = ex.Message }, statusCode: ex.StatusCode); }
    catch (Npgsql.NpgsqlException ex)
    {
        app.Logger.LogError(ex, "Database error during OTP verify");
        return Results.Json(new { error = "Database connection failed. Set your real Supabase ConnectionStrings:Default in appsettings.Local.json." }, statusCode: 503);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Unhandled OTP verify error");
        return Results.Json(new { error = ex.Message }, statusCode: 500);
    }
});

auth.MapGet("/me", (ClaimsPrincipal u) =>
{
    if (u.Identity?.IsAuthenticated != true) return Results.Ok(new { authenticated = false });
    return Results.Ok(new SessionDto(
        u.Identity.Name ?? "", u.FindFirstValue(ClaimTypes.Role) ?? "", u.FindFirstValue("workspace") ?? "", u.FindFirstValue("home") ?? "#/rooms"));
});

auth.MapPost("/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Ok(new { });
});

/* ---------- Room catalog (any signed-in user) ---------- */
var rooms = app.MapGroup("/api/rooms").RequireAuthorization();
rooms.MapGet("", (IRoomCatalog c, string? location, int? typeId, decimal? maxPrice, string? status, string? sort) =>
    Run(async () => await c.SearchAsync(location, typeId, maxPrice, status, sort)));
rooms.MapGet("/filters", (IRoomCatalog c) => Run(async () => await c.GetFiltersAsync()));
rooms.MapGet("/{id:int}", (IRoomCatalog c, int id) => Run(async () => await c.GetAsync(id)));

// Live availability for the date pickers, plus the dates already taken.
rooms.MapGet("/{id:int}/availability", (IBookingService b, int id, string? checkIn, string? checkOut) =>
    Run(async () => await b.CheckAsync(id, checkIn, checkOut)));
rooms.MapGet("/{id:int}/blocked", (IBookingService b, int id) => Run(async () => await b.BlockedAsync(id)));

/* ---------- Bookings (customers only; the user id always comes from the signed cookie, never the request) ---------- */
static int Uid(ClaimsPrincipal u) => int.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
var bookings = app.MapGroup("/api/bookings").RequireAuthorization("Customer");
bookings.MapGet("", (IBookingService b, ClaimsPrincipal u) => Run(async () => await b.ListMineAsync(Uid(u))));
bookings.MapPost("", (IBookingService b, ClaimsPrincipal u, CreateBookingDto d) => Run(async () => await b.CreateAsync(Uid(u), d)));
bookings.MapPost("/{id:int}/cancel", (IBookingService b, ClaimsPrincipal u, int id) => Run(async () => await b.CancelAsync(Uid(u), id)));

/* ---------- Guest Hospitality Services (Module 4: FR-07 to FR-09) ---------- */
var services = app.MapGroup("/api/services").RequireAuthorization("Customer");
services.MapGet("/overview", (IHospitalityService h, ClaimsPrincipal u) => Run(async () => await h.GetCustomerOverviewAsync(Uid(u))));
services.MapGet("/menu", (IHospitalityService h) => Run(async () => await h.ListMenuAsync(availableOnly: false)));
services.MapPost("/laundry", (IHospitalityService h, ClaimsPrincipal u, CreateLaundryDto d) => Run(async () => await h.CreateLaundryAsync(Uid(u), d)));
services.MapPost("/laundry/{id:int}/cancel", (IHospitalityService h, ClaimsPrincipal u, int id) => Run(async () => await h.CancelLaundryAsync(Uid(u), id)));
services.MapPost("/cleaning", (IHospitalityService h, ClaimsPrincipal u, CreateCleaningDto d) => Run(async () => await h.CreateCleaningAsync(Uid(u), d)));
services.MapPost("/cleaning/{id:int}/cancel", (IHospitalityService h, ClaimsPrincipal u, int id) => Run(async () => await h.CancelCleaningAsync(Uid(u), id)));
services.MapPost("/food-orders", (IHospitalityService h, ClaimsPrincipal u, CreateFoodOrderDto d) => Run(async () => await h.CreateFoodOrderAsync(Uid(u), d)));
services.MapPost("/food-orders/{id:int}/cancel", (IHospitalityService h, ClaimsPrincipal u, int id) => Run(async () => await h.CancelFoodOrderAsync(Uid(u), id)));

/* ---------- Admin Control Panel (Module 5: FR-10) ---------- */
var admin = app.MapGroup("/api/admin").RequireAuthorization("Admin");
admin.MapGet("/summary", (IRoomCatalog c) => Run(async () => await c.GetSummaryAsync()));
admin.MapPut("/rooms/{id:int}/availability", (IRoomCatalog c, int id, AvailabilityDto d) =>
    Run(async () => await c.SetAvailabilityAsync(id, d.Status)));
admin.MapPost("/rooms", (IRoomCatalog c, UpsertRoomDto d) => Run(async () => await c.CreateRoomAsync(d)));
admin.MapPut("/rooms/{id:int}", (IRoomCatalog c, int id, UpsertRoomDto d) => Run(async () => await c.UpdateRoomAsync(id, d)));
admin.MapPost("/rooms/{id:int}/images", (IRoomCatalog c, int id, RoomImageInputDto d) => Run(async () => await c.AddImageAsync(id, d)));
admin.MapPut("/rooms/{id:int}/images/{imageId:int}/primary", (IRoomCatalog c, int id, int imageId) =>
    Run(async () => await c.SetPrimaryImageAsync(id, imageId)));
admin.MapDelete("/rooms/{id:int}/images/{imageId:int}", (IRoomCatalog c, int id, int imageId) =>
    Run(async () => await c.DeleteImageAsync(id, imageId)));

admin.MapGet("/bookings", (IBookingService b) => Run(async () => await b.ListAllAdminAsync()));
admin.MapPost("/bookings/{id:int}/approve", (IBookingService b, int id) => Run(async () => await b.ApproveAdminAsync(id)));
admin.MapPost("/bookings/{id:int}/cancel", (IBookingService b, int id) => Run(async () => await b.CancelAdminAsync(id)));

admin.MapGet("/menu", (IHospitalityService h) => Run(async () => await h.ListMenuAsync(availableOnly: false)));
admin.MapPost("/menu", (IHospitalityService h, CreateMenuItemDto d) => Run(async () => await h.CreateMenuItemAsync(d)));
admin.MapPut("/menu/{id:int}/availability", (IHospitalityService h, int id) => Run(async () => await h.ToggleMenuAvailabilityAsync(id)));

admin.MapGet("/services", (IHospitalityService h) => Run(async () => await h.GetAdminOverviewAsync()));
admin.MapPut("/laundry/{id:int}/status", (IHospitalityService h, int id, UpdateServiceStatusDto d) =>
    Run(async () => await h.UpdateLaundryStatusAdminAsync(id, d)));
admin.MapPut("/cleaning/{id:int}/status", (IHospitalityService h, int id, UpdateServiceStatusDto d) =>
    Run(async () => await h.UpdateCleaningStatusAdminAsync(id, d)));
admin.MapPut("/food-orders/{id:int}/status", (IHospitalityService h, int id, UpdateServiceStatusDto d) =>
    Run(async () => await h.UpdateFoodOrderStatusAdminAsync(id, d)));

app.Run();

record SignUpDto(UserRole Role, string Name, string Email, string? Phone, string Password);
record LoginDto(UserRole Role, string Email, string Password);
record RequestDto(UserRole Role, string Identifier);
record ChallengeDto(Guid ChallengeId);
record VerifyDto(Guid ChallengeId, string Code, bool Keep = false);
record AvailabilityDto(AvailabilityStatus Status);
record SessionDto(string FullName, string Role, string Workspace, string HomeRoute);
