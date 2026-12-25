using Npgsql;
using Solene.Models;

namespace Solene.Data;

public interface IUserRepository
{
    Task<User?> FindByIdAsync(int id);
    Task<User?> FindByEmailAsync(string email, UserRole role);
    Task<User?> FindByIdentifierAsync(string emailOrPhone, UserRole role);
    Task TouchLastLoginAsync(int id);
    Task<bool> EmailExistsAsync(string email);
    Task<User> CreateAsync(UserRole role, string name, string email, string? phone, string passwordHash);
}

public interface IOtpRepository
{
    Task SaveAsync(OtpChallenge challenge);
    Task<OtpChallenge?> GetAsync(Guid id);
    Task UpdateAsync(OtpChallenge challenge);
}

public abstract class SqlRepositoryBase
{
    private readonly string _connectionString;
    protected SqlRepositoryBase(IConfiguration config) =>
        _connectionString = config.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Missing connection string 'Default'.");

    protected async Task<SqlConnection> OpenAsync()
    {
        var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();
        return conn;
    }
}

public sealed class SqlUserRepository : SqlRepositoryBase, IUserRepository
{
    public SqlUserRepository(IConfiguration config) : base(config) { }

    private const string Select = "SELECT Id, FullName, Email, Phone, PasswordHash, Role FROM Users ";

    public Task<User?> FindByIdAsync(int id) =>
        QueryOneAsync("WHERE Id = @v", new SqlParameter("@v", id));

    public Task<User?> FindByEmailAsync(string email, UserRole role) =>
        QueryOneAsync("WHERE Email = @v AND Role = @r", new SqlParameter("@v", email), new SqlParameter("@r", role.ToString()));

    public Task<User?> FindByIdentifierAsync(string emailOrPhone, UserRole role) =>
        QueryOneAsync("WHERE (Email = @v OR Phone = @v) AND Role = @r", new SqlParameter("@v", emailOrPhone), new SqlParameter("@r", role.ToString()));

    public async Task TouchLastLoginAsync(int id)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("UPDATE Users SET LastLoginAt = (now() at time zone 'utc') WHERE Id = @id", conn);
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<bool> EmailExistsAsync(string email)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("SELECT COUNT(1)::int FROM Users WHERE Email = @e", conn);
        cmd.Parameters.AddWithValue("@e", email);
        return (int)(await cmd.ExecuteScalarAsync())! > 0;
    }

    public async Task<User> CreateAsync(UserRole role, string name, string email, string? phone, string passwordHash)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            @"INSERT INTO Users (FullName, Email, Phone, PasswordHash, Role)
              VALUES (@n, @e, @p, @h, @r) RETURNING Id", conn);
        cmd.Parameters.AddWithValue("@n", name);
        cmd.Parameters.AddWithValue("@e", email);
        cmd.Parameters.AddWithValue("@p", (object?)phone ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@h", passwordHash);
        cmd.Parameters.AddWithValue("@r", role.ToString());
        try
        {
            var id = (int)(await cmd.ExecuteScalarAsync())!;
            return User.Create(role, id, name, email, phone, passwordHash);
        }
        catch (PostgresException ex) when (ex.SqlState == "23505")   // unique email/phone violated
        {
            throw new InvalidOperationException("duplicate", ex);
        }
    }

    private async Task<User?> QueryOneAsync(string where, params SqlParameter[] ps)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(Select + where + " LIMIT 1", conn);   // always parameterised: no SQL injection
        cmd.Parameters.AddRange(ps);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return null;
        return User.Create(
            Enum.Parse<UserRole>(r.GetString(5)), r.GetInt32(0), r.GetString(1), r.GetString(2),
            r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4));
    }
}

public sealed class SqlOtpRepository : SqlRepositoryBase, IOtpRepository
{
    public SqlOtpRepository(IConfiguration config) : base(config) { }

    public async Task SaveAsync(OtpChallenge c)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            "INSERT INTO OtpChallenges (Id, UserId, CodeHash, ExpiresAtUtc) VALUES (@id, @u, @h, @e)", conn);
        cmd.Parameters.AddWithValue("@id", c.Id);
        cmd.Parameters.AddWithValue("@u", c.UserId);
        cmd.Parameters.AddWithValue("@h", c.CodeHash);
        cmd.Parameters.AddWithValue("@e", c.ExpiresAtUtc);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<OtpChallenge?> GetAsync(Guid id)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand(
            "SELECT Id, UserId, CodeHash, ExpiresAtUtc, Attempts, Consumed FROM OtpChallenges WHERE Id = @id", conn);
        cmd.Parameters.AddWithValue("@id", id);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return null;
        return new OtpChallenge
        {
            Id = r.GetGuid(0), UserId = r.GetInt32(1), CodeHash = r.GetString(2),
            ExpiresAtUtc = r.GetDateTime(3), Attempts = r.GetInt32(4), Consumed = r.GetBoolean(5)
        };
    }

    public async Task UpdateAsync(OtpChallenge c)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new SqlCommand("UPDATE OtpChallenges SET Attempts = @a, Consumed = @c WHERE Id = @id", conn);
        cmd.Parameters.AddWithValue("@a", c.Attempts);
        cmd.Parameters.AddWithValue("@c", c.Consumed);
        cmd.Parameters.AddWithValue("@id", c.Id);
        await cmd.ExecuteNonQueryAsync();
    }
}

/// <summary>Inserts demo accounts on first run (passwords are hashed in C#, not stored in schema.sql).</summary>
public sealed class DbSeeder : SqlRepositoryBase
{
    public DbSeeder(IConfiguration config) : base(config) { }

    public async Task SeedAsync()
    {
        await using var conn = await OpenAsync();
        await InsertAsync(conn, "Ayesha Khan", "customer@solene.com", "+923001234567", "Solene@123", UserRole.Customer);
        await InsertAsync(conn, "Bilal Ahmed", "admin@solene.com",    "+923007654321", "Solene@123", UserRole.Admin);
        await InsertAsync(conn, "Hamza Raza",  "hamza@solene.com",    "+923005550123", "Solene@123", UserRole.Customer);
        await SeedBookingsAsync(conn);
        await SeedHospitalityAsync(conn);
    }

    // Sample reservations, dated relative to today so the demo always shows past, current, upcoming, pending and cancelled stays.
    // Hamza's stays on rooms 1 and 5 let you try the overlap error as Ayesha, and row 7 starts Pending for Admin approval.
    private static async Task SeedBookingsAsync(SqlConnection conn)
    {
        await using var cmd = new SqlCommand(@"
DO $$
DECLARE v_a int; v_h int; v_t date := (now() at time zone 'utc')::date; r record; v_bid int;
BEGIN
  IF EXISTS (SELECT 1 FROM Bookings) THEN RETURN; END IF;
  SELECT Id INTO v_a FROM Users WHERE Email = 'customer@solene.com';
  SELECT Id INTO v_h FROM Users WHERE Email = 'hamza@solene.com';
  FOR r IN SELECT * FROM (VALUES
     (1, v_a, 16, -45, -42, 2, 'Confirmed', 'Card', 'Paid'),
     (2, v_a,  8, -21, -18, 2, 'Confirmed', 'Card', 'Paid'),
     (3, v_a,  2,  -1,   2, 2, 'Confirmed', 'Card', 'Paid'),
     (4, v_a,  4,  10,  14, 3, 'Confirmed', 'PayAtProperty', 'Pending'),
     (5, v_a, 11,  20,  23, 2, 'Cancelled', 'Card', 'Refunded'),
     (6, v_h,  1,   5,   9, 1, 'Confirmed', 'Card', 'Paid'),
     (7, v_h,  5,   3,   6, 4, 'Pending', 'PayAtProperty', 'Pending')
   ) s(seq, userid, roomid, startoff, endoff, guests, bstatus, method, pstatus) ORDER BY seq
  LOOP
    INSERT INTO Bookings (UserId, RoomId, CheckIn, CheckOut, Guests, PricePerNight, TotalAmount, Status, CancelledAt)
    SELECT r.userid, r.roomid, v_t + r.startoff, v_t + r.endoff, r.guests, rm.PricePerNight,
           rm.PricePerNight * (r.endoff - r.startoff), r.bstatus,
           CASE WHEN r.bstatus = 'Cancelled' THEN now() at time zone 'utc' END
    FROM Rooms rm WHERE rm.Id = r.roomid
    RETURNING Id INTO v_bid;
    INSERT INTO Payments (BookingId, Amount, Method, Status, PaidAt, RefundedAt, TransactionRef)
    SELECT v_bid, rm.PricePerNight * (r.endoff - r.startoff), r.method, r.pstatus,
           CASE WHEN r.pstatus IN ('Paid','Refunded') THEN now() at time zone 'utc' END,
           CASE WHEN r.pstatus = 'Refunded' THEN now() at time zone 'utc' END,
           CASE WHEN r.method = 'Card' THEN 'TXN-' || v_bid END
    FROM Rooms rm WHERE rm.Id = r.roomid;
  END LOOP;
END $$;", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task SeedHospitalityAsync(SqlConnection conn)
    {
        await using var cmd = new SqlCommand(@"
DO $$
DECLARE
  v_a int; v_h int; v_t date := (now() at time zone 'utc')::date; v_now timestamp := now() at time zone 'utc';
  v_act int; v_past int; v_ham int; v_actroom text; v_hamroom text; v_o int;
BEGIN
  SELECT Id INTO v_a FROM Users WHERE Email = 'customer@solene.com';
  SELECT Id INTO v_h FROM Users WHERE Email = 'hamza@solene.com';
  SELECT Id INTO v_act  FROM Bookings WHERE UserId = v_a AND Status = 'Confirmed' AND CheckIn <= v_t AND CheckOut > v_t ORDER BY Id LIMIT 1;
  SELECT Id INTO v_past FROM Bookings WHERE UserId = v_a AND Status = 'Confirmed' AND CheckOut <= v_t ORDER BY CheckOut DESC LIMIT 1;
  SELECT Id INTO v_ham  FROM Bookings WHERE UserId = v_h AND Status = 'Confirmed' ORDER BY Id LIMIT 1;

  IF NOT EXISTS (SELECT 1 FROM LaundryRequests) AND v_act IS NOT NULL THEN
    INSERT INTO LaundryRequests (BookingId, UserId, RequestDate, Details, RequestStatus, CreatedAt, UpdatedAt) VALUES
      (v_act, v_a, v_t, '2 linen shirts, 1 pair of chinos - gentle wash & steam press', 'InProgress', v_now - interval '5 hours', v_now - interval '3 hours'),
      (v_act, v_a, v_t + 1, '1 wool shawl - dry clean only, fold with tissue paper', 'Pending', v_now - interval '40 minutes', NULL);
    IF v_past IS NOT NULL THEN
      INSERT INTO LaundryRequests (BookingId, UserId, RequestDate, Details, RequestStatus, CreatedAt, UpdatedAt) VALUES
        (v_past, v_a, v_t - 20, '3 cotton kurtas, 2 trousers - express same-day wash', 'Completed', v_now - interval '20 days', v_now - interval '19 days');
    END IF;
    IF v_ham IS NOT NULL THEN
      INSERT INTO LaundryRequests (BookingId, UserId, RequestDate, Details, RequestStatus, CreatedAt, UpdatedAt) VALUES
        (v_ham, v_h, v_t + 5, '1 navy blazer, 2 dress shirts - press before morning meeting', 'Pending', v_now - interval '1 hour', NULL);
    END IF;
  END IF;

  IF NOT EXISTS (SELECT 1 FROM CleaningRequests) THEN
    IF v_act IS NOT NULL THEN
      INSERT INTO CleaningRequests (BookingId, UserId, PreferredDateTime, Notes, RequestStatus, CreatedAt, UpdatedAt) VALUES
        (v_act, v_a, (v_t + 1)::timestamp + interval '11 hours', 'Fresh bath towels, refill drinking water & turn-down service', 'Pending', v_now - interval '2 hours', NULL),
        (v_act, v_a, v_t::timestamp + interval '14 hours', 'Quick tidy-up and extra pillows', 'Completed', v_now - interval '12 hours', v_now - interval '9 hours');
    END IF;
    IF v_ham IS NOT NULL THEN
      INSERT INTO CleaningRequests (BookingId, UserId, PreferredDateTime, Notes, RequestStatus, CreatedAt, UpdatedAt) VALUES
        (v_ham, v_h, (v_t + 5)::timestamp + interval '16 hours', 'Pre-arrival hypoallergenic bedding check', 'InProgress', v_now - interval '3 hours', v_now - interval '1 hour');
    END IF;
  END IF;

  IF NOT EXISTS (SELECT 1 FROM FoodOrders) AND EXISTS (SELECT 1 FROM MenuItems) THEN
    SELECT b.Id, r.RoomName INTO v_act, v_actroom FROM Bookings b JOIN Rooms r ON r.Id = b.RoomId
      WHERE b.UserId = v_a AND b.Status = 'Confirmed' AND b.CheckIn <= v_t AND b.CheckOut > v_t ORDER BY b.Id LIMIT 1;
    SELECT b.Id, r.RoomName INTO v_ham, v_hamroom FROM Bookings b JOIN Rooms r ON r.Id = b.RoomId
      WHERE b.UserId = v_h AND b.Status = 'Confirmed' ORDER BY b.Id LIMIT 1;

    IF v_act IS NOT NULL THEN
      INSERT INTO FoodOrders (BookingId, UserId, OrderDateTime, DeliveryRoom, TotalAmount, OrderStatus, Notes, UpdatedAt)
      VALUES (v_act, v_a, v_now - interval '25 minutes', v_actroom, 2560.00, 'Preparing', 'Please include extra mint chutney', v_now - interval '10 minutes') RETURNING Id INTO v_o;
      INSERT INTO FoodOrderItems (FoodOrderId, MenuItemId, Quantity, UnitPrice, Subtotal)
        SELECT v_o, m.Id, q.qty, m.Price, m.Price * q.qty FROM (VALUES (4, 1), (10, 1), (3, 1)) q(id, qty) JOIN MenuItems m ON m.Id = q.id;
      UPDATE FoodOrders SET TotalAmount = (SELECT SUM(Subtotal) FROM FoodOrderItems WHERE FoodOrderId = v_o) WHERE Id = v_o;

      INSERT INTO FoodOrders (BookingId, UserId, OrderDateTime, DeliveryRoom, TotalAmount, OrderStatus, Notes, UpdatedAt)
      VALUES (v_act, v_a, v_now - interval '18 hours', v_actroom, 1900.00, 'Delivered', 'Leave tray at courtyard bench', v_now - interval '17 hours') RETURNING Id INTO v_o;
      INSERT INTO FoodOrderItems (FoodOrderId, MenuItemId, Quantity, UnitPrice, Subtotal)
        SELECT v_o, m.Id, q.qty, m.Price, m.Price * q.qty FROM (VALUES (1, 2)) q(id, qty) JOIN MenuItems m ON m.Id = q.id;
      UPDATE FoodOrders SET TotalAmount = (SELECT SUM(Subtotal) FROM FoodOrderItems WHERE FoodOrderId = v_o) WHERE Id = v_o;
    END IF;

    IF v_ham IS NOT NULL THEN
      INSERT INTO FoodOrders (BookingId, UserId, OrderDateTime, DeliveryRoom, TotalAmount, OrderStatus, Notes, UpdatedAt)
      VALUES (v_ham, v_h, v_now - interval '12 minutes', v_hamroom, 1660.00, 'Out for Delivery', 'Call upon arrival at gate', v_now - interval '3 minutes') RETURNING Id INTO v_o;
      INSERT INTO FoodOrderItems (FoodOrderId, MenuItemId, Quantity, UnitPrice, Subtotal)
        SELECT v_o, m.Id, q.qty, m.Price, m.Price * q.qty FROM (VALUES (7, 1), (11, 1)) q(id, qty) JOIN MenuItems m ON m.Id = q.id;
      UPDATE FoodOrders SET TotalAmount = (SELECT SUM(Subtotal) FROM FoodOrderItems WHERE FoodOrderId = v_o) WHERE Id = v_o;
    END IF;
  END IF;
END $$;", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task InsertAsync(SqlConnection conn, string name, string email, string phone, string pw, UserRole role)
    {
        await using var cmd = new SqlCommand(
            @"INSERT INTO Users (FullName, Email, Phone, PasswordHash, Role) VALUES (@n, @e, @p, @h, @r)
              ON CONFLICT DO NOTHING", conn);
        cmd.Parameters.AddWithValue("@n", name);
        cmd.Parameters.AddWithValue("@e", email);
        cmd.Parameters.AddWithValue("@p", phone);
        cmd.Parameters.AddWithValue("@h", Services.PasswordHasher.Hash(pw));
        cmd.Parameters.AddWithValue("@r", role.ToString());
        await cmd.ExecuteNonQueryAsync();
    }
}
