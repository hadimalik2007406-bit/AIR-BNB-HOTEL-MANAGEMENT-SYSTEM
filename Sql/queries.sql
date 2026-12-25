/* Reference queries for the room catalog. Run in SSMS / Azure Data Studio against SolenePms. */
USE SolenePms;
GO

-- 1. Everything, cheapest first
EXEC dbo.usp_SearchRooms @Sort = 'price_asc';

-- 2. Lahore, Double rooms, up to Rs 20,000, available only
EXEC dbo.usp_SearchRooms @Location = N'Lahore', @RoomTypeId = 2, @MaxPrice = 20000, @Status = 'Available';

-- 3. Partial area search ("gul" finds Gulberg III)
EXEC dbo.usp_SearchRooms @Location = N'gul';

-- 4. Room detail: the room ...
SELECT r.*, t.Name AS RoomTypeName
FROM dbo.Rooms r JOIN dbo.RoomTypes t ON t.Id = r.RoomTypeId
WHERE r.Id = 7;

-- 5. ... and its gallery, cover image first
SELECT Id, ImageUrl, Caption, SortOrder, IsPrimary
FROM dbo.RoomImages WHERE RoomId = 7 ORDER BY IsPrimary DESC, SortOrder, Id;

-- 6. Filter options for the search UI
SELECT Id, Name FROM dbo.RoomTypes ORDER BY Id;
SELECT City, Area, COUNT(*) AS Rooms FROM dbo.Rooms GROUP BY City, Area ORDER BY City, Area;
SELECT MIN(PricePerNight) AS MinPrice, MAX(PricePerNight) AS MaxPrice FROM dbo.Rooms;

-- 7. Admin overview
SELECT COUNT(*) AS TotalRooms,
       SUM(CASE WHEN AvailabilityStatus = 'Available'   THEN 1 ELSE 0 END) AS AvailableRooms,
       SUM(CASE WHEN AvailabilityStatus = 'Booked'      THEN 1 ELSE 0 END) AS BookedRooms,
       SUM(CASE WHEN AvailabilityStatus = 'Maintenance' THEN 1 ELSE 0 END) AS MaintenanceRooms,
       AVG(PricePerNight) AS AvgNightlyPrice
FROM dbo.Rooms;

-- 8. Admin changes availability (rolled back so running this file does not change your data)
BEGIN TRAN;
UPDATE dbo.Rooms SET AvailabilityStatus = 'Maintenance' WHERE Id = 1;
SELECT Id, RoomName, AvailabilityStatus FROM dbo.Rooms WHERE Id = 1;
ROLLBACK;

/* ===================== Module 3: bookings and payments =====================
   Every query uses parameters (@Name). The C# code does the same with SqlParameter,
   so user input is never glued into SQL text (no SQL injection). */

-- 6. Is room 2 free from 1 Mar to 5 Mar?  (0 rows = free)
EXEC sp_executesql
  N'SELECT CheckIn, CheckOut FROM dbo.Bookings
    WHERE RoomId = @RoomId AND Status = ''Confirmed'' AND CheckIn < @CheckOut AND CheckOut > @CheckIn',
  N'@RoomId INT, @CheckIn DATE, @CheckOut DATE', @RoomId = 2, @CheckIn = '2027-03-01', @CheckOut = '2027-03-05';

-- 7. All rooms that are free for a stay (use for a "search by dates" feature)
EXEC sp_executesql
  N'SELECT r.Id, r.RoomName, r.PricePerNight, r.PricePerNight * DATEDIFF(DAY, @CheckIn, @CheckOut) AS Total
    FROM dbo.Rooms r
    WHERE r.AvailabilityStatus = ''Available'' AND r.MaxGuests >= @Guests
      AND NOT EXISTS (SELECT 1 FROM dbo.Bookings b WHERE b.RoomId = r.Id AND b.Status = ''Confirmed''
                      AND b.CheckIn < @CheckOut AND b.CheckOut > @CheckIn)
    ORDER BY r.PricePerNight',
  N'@CheckIn DATE, @CheckOut DATE, @Guests INT', @CheckIn = '2027-03-01', @CheckOut = '2027-03-05', @Guests = 2;

-- 8. Create a booking (Card = paid at once, PayAtProperty = pending). Try it twice to see the overlap error.
DECLARE @NewId INT;
EXEC dbo.usp_CreateBooking @UserId = 1, @RoomId = 2, @CheckIn = '2027-03-01', @CheckOut = '2027-03-04',
     @Guests = 2, @Method = 'Card', @BookingId = @NewId OUTPUT;
SELECT @NewId AS NewBookingId;

-- 9. My bookings with payment status, newest stays first
EXEC sp_executesql
  N'SELECT b.Id, CONCAT(''SL-'', b.Id) AS Reference, r.RoomName, b.CheckIn, b.CheckOut,
           DATEDIFF(DAY, b.CheckIn, b.CheckOut) AS Nights, b.TotalAmount, b.Status AS BookingStatus,
           p.Method, p.Status AS PaymentStatus
    FROM dbo.Bookings b JOIN dbo.Rooms r ON r.Id = b.RoomId JOIN dbo.Payments p ON p.BookingId = b.Id
    WHERE b.UserId = @UserId ORDER BY b.CheckIn DESC',
  N'@UserId INT', @UserId = 1;

-- 10. Cancel booking 1004 for user 1 (frees the dates, refunds a paid payment)
EXEC dbo.usp_CancelBooking @BookingId = 1004, @UserId = 1, @Today = '2027-01-01';

-- 11. Money summary by payment status
SELECT Status, COUNT(*) AS Payments, SUM(Amount) AS TotalAmount FROM dbo.Payments GROUP BY Status;

-- 12. Integrity check: confirmed stays of one room that overlap (must return 0 rows)
SELECT a.Id AS BookingA, b.Id AS BookingB, a.RoomId
FROM dbo.Bookings a JOIN dbo.Bookings b ON a.RoomId = b.RoomId AND a.Id < b.Id
WHERE a.Status = 'Confirmed' AND b.Status = 'Confirmed' AND a.CheckIn < b.CheckOut AND a.CheckOut > b.CheckIn;

/* ===================== Modules 4 & 5: Guest Hospitality Services & Admin Panel ===================== */

-- 13. Submit a Laundry Request for an active confirmed booking (FR-07)
EXEC sp_executesql
  N'INSERT INTO dbo.LaundryRequests (BookingId, UserId, RequestDate, Details, RequestStatus)
    OUTPUT INSERTED.Id
    SELECT b.Id, @UserId, @RequestDate, @Details, ''Pending''
    FROM dbo.Bookings b
    WHERE b.Id = @BookingId AND b.UserId = @UserId AND b.Status = ''Confirmed'' AND b.CheckOut > @Today;',
  N'@BookingId INT, @UserId INT, @RequestDate DATE, @Details NVARCHAR(600), @Today DATE',
  @BookingId = 1003, @UserId = 1, @RequestDate = '2026-12-16', @Details = N'3 shirts, 2 trousers - express wash & steam iron', @Today = '2026-12-15';

-- 14. Track Guest Laundry Requests joined with Room & Booking reference
EXEC sp_executesql
  N'SELECT l.Id, CONCAT(''LR-'', l.Id) AS RequestCode, CONCAT(''SL-'', b.Id) AS BookingRef,
           r.RoomName, l.RequestDate, l.Details, l.RequestStatus, l.CreatedAt, l.UpdatedAt
    FROM dbo.LaundryRequests l
    JOIN dbo.Bookings b ON b.Id = l.BookingId
    JOIN dbo.Rooms r ON r.Id = b.RoomId
    WHERE l.UserId = @UserId
    ORDER BY l.CreatedAt DESC;',
  N'@UserId INT', @UserId = 1;

-- 15. Submit and Track Room Cleaning Requests (FR-08)
EXEC sp_executesql
  N'INSERT INTO dbo.CleaningRequests (BookingId, UserId, PreferredDateTime, Notes, RequestStatus)
    OUTPUT INSERTED.Id
    SELECT b.Id, @UserId, @PreferredDateTime, @Notes, ''Pending''
    FROM dbo.Bookings b
    WHERE b.Id = @BookingId AND b.UserId = @UserId AND b.Status = ''Confirmed'' AND b.CheckOut > @Today;',
  N'@BookingId INT, @UserId INT, @PreferredDateTime DATETIME2, @Notes NVARCHAR(500), @Today DATE',
  @BookingId = 1003, @UserId = 1, @PreferredDateTime = '2026-12-16 11:00:00', @Notes = N'Fresh bath towels and hypoallergenic pillows please.', @Today = '2026-12-15';

SELECT c.Id, CONCAT('CL-', c.Id) AS RequestCode, CONCAT('SL-', b.Id) AS BookingRef,
       r.RoomName, c.PreferredDateTime, c.Notes, c.RequestStatus, c.CreatedAt
FROM dbo.CleaningRequests c
JOIN dbo.Bookings b ON b.Id = c.BookingId
JOIN dbo.Rooms r ON r.Id = b.RoomId
ORDER BY c.CreatedAt DESC;

-- 16. Browse Categorized MenuItems (FR-09)
SELECT Id, ItemName, Description, Price, Category, AvailabilityStatus
FROM dbo.MenuItems
WHERE AvailabilityStatus = 'Available'
ORDER BY Category, ItemName;

-- 17. Place a multi-item FoodOrder with FoodOrderItems and server-computed subtotals (FR-09)
BEGIN TRAN;
DECLARE @OrderId INT;
INSERT INTO dbo.FoodOrders (BookingId, UserId, DeliveryRoom, TotalAmount, OrderStatus, Notes)
VALUES (1003, 1, N'Walled City Haveli Double', 1.00, 'Pending', N'Ring doorbell gently');
SET @OrderId = SCOPE_IDENTITY();

INSERT INTO dbo.FoodOrderItems (FoodOrderId, MenuItemId, Quantity, UnitPrice, Subtotal)
SELECT @OrderId, m.Id, q.Qty, m.Price, m.Price * q.Qty
FROM (VALUES (1, 2), (10, 2)) q(MenuItemId, Qty)
JOIN dbo.MenuItems m ON m.Id = q.MenuItemId AND m.AvailabilityStatus = 'Available';

UPDATE o
SET TotalAmount = (SELECT SUM(Subtotal) FROM dbo.FoodOrderItems WHERE FoodOrderId = o.Id)
FROM dbo.FoodOrders o WHERE o.Id = @OrderId;

SELECT o.*, i.MenuItemId, m.ItemName, i.Quantity, i.UnitPrice, i.Subtotal
FROM dbo.FoodOrders o
JOIN dbo.FoodOrderItems i ON i.FoodOrderId = o.Id
JOIN dbo.MenuItems m ON m.Id = i.MenuItemId
WHERE o.Id = @OrderId;
ROLLBACK;

-- 18. Track Food Orders & itemized line items for a customer
EXEC sp_executesql
  N'SELECT o.Id AS FoodOrderId, CONCAT(''FO-'', o.Id) AS OrderCode, CONCAT(''SL-'', o.BookingId) AS BookingRef,
           o.DeliveryRoom, o.OrderDateTime, o.TotalAmount, o.OrderStatus, o.Notes,
           i.Id AS FoodOrderItemId, i.MenuItemId, m.ItemName, m.Category, i.Quantity, i.UnitPrice, i.Subtotal
    FROM dbo.FoodOrders o
    JOIN dbo.FoodOrderItems i ON i.FoodOrderId = o.Id
    JOIN dbo.MenuItems m ON m.Id = i.MenuItemId
    WHERE o.UserId = @UserId
    ORDER BY o.OrderDateTime DESC, i.Id;',
  N'@UserId INT', @UserId = 1;

-- 19. Admin: Toggle MenuItem availability & Advance Service / FoodOrder statuses (FR-10)
BEGIN TRAN;
UPDATE dbo.MenuItems
SET AvailabilityStatus = CASE WHEN AvailabilityStatus = 'Available' THEN 'Unavailable' ELSE 'Available' END
WHERE Id = 9;

UPDATE dbo.LaundryRequests
SET RequestStatus = 'InProgress', UpdatedAt = SYSUTCDATETIME()
WHERE Id = 1 AND RequestStatus = 'Pending';

UPDATE dbo.CleaningRequests
SET RequestStatus = 'Completed', UpdatedAt = SYSUTCDATETIME()
WHERE Id = 1 AND RequestStatus IN ('Pending', 'InProgress');

UPDATE dbo.FoodOrders
SET OrderStatus = 'Preparing', UpdatedAt = SYSUTCDATETIME()
WHERE Id = 1 AND OrderStatus = 'Pending';
ROLLBACK;
