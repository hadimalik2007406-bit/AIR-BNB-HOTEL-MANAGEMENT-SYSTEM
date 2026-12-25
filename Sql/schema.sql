/* ============================================================================
   Solene Stays - SQL Server schema (Modules 1 and 2: accounts, room catalog)
   Safe to run more than once. Also upgrades a database created by the first
   version of this project (Manager/Owner roles become Customer/Admin).
   ========================================================================== */
IF DB_ID('SolenePms') IS NULL CREATE DATABASE SolenePms;
GO
USE SolenePms;
GO

/* ---------- Users ---------- */
IF OBJECT_ID('dbo.Users') IS NULL
CREATE TABLE dbo.Users (
    Id            INT IDENTITY(1,1) CONSTRAINT PK_Users PRIMARY KEY,
    FullName      NVARCHAR(100)  NOT NULL,
    Email         NVARCHAR(160)  NOT NULL CONSTRAINT UQ_Users_Email UNIQUE,
    Phone         NVARCHAR(30)   NULL,
    PasswordHash  NVARCHAR(200)  NOT NULL,
    Role          NVARCHAR(20)   NOT NULL CONSTRAINT CK_Users_Role CHECK (Role IN ('Customer','Admin')),
    LastLoginAt   DATETIME2      NULL,
    CreatedAt     DATETIME2      NOT NULL CONSTRAINT DF_Users_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO
IF OBJECT_ID('dbo.OtpChallenges') IS NULL
CREATE TABLE dbo.OtpChallenges (
    Id           UNIQUEIDENTIFIER CONSTRAINT PK_OtpChallenges PRIMARY KEY,
    UserId       INT           NOT NULL CONSTRAINT FK_Otp_Users REFERENCES dbo.Users(Id),
    CodeHash     NVARCHAR(100) NOT NULL,
    ExpiresAtUtc DATETIME2     NOT NULL,
    Attempts     INT           NOT NULL CONSTRAINT DF_Otp_Attempts DEFAULT 0,
    Consumed     BIT           NOT NULL CONSTRAINT DF_Otp_Consumed DEFAULT 0
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Users_Phone')
    CREATE UNIQUE INDEX UX_Users_Phone ON dbo.Users(Phone) WHERE Phone IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_OtpChallenges_UserId')
    CREATE INDEX IX_OtpChallenges_UserId ON dbo.OtpChallenges(UserId);
GO

/* Upgrade from v1 (Manager/Owner). Old demo accounts are removed; real sign-ups keep working as Customers. */
DECLARE @oldCk sysname = (SELECT TOP 1 name FROM sys.check_constraints
                          WHERE parent_object_id = OBJECT_ID('dbo.Users') AND definition LIKE '%Manager%');
IF @oldCk IS NOT NULL
BEGIN
    DELETE o FROM dbo.OtpChallenges o JOIN dbo.Users u ON u.Id = o.UserId
        WHERE u.Email IN ('manager@solene.com', 'owner@solene.com');
    DELETE FROM dbo.Users WHERE Email IN ('manager@solene.com', 'owner@solene.com');
    EXEC('ALTER TABLE dbo.Users DROP CONSTRAINT ' + @oldCk);
    UPDATE dbo.Users SET Role = 'Customer' WHERE Role IN ('Manager', 'Owner');
    ALTER TABLE dbo.Users ADD CONSTRAINT CK_Users_Role CHECK (Role IN ('Customer', 'Admin'));
END
GO

/* ---------- RoomTypes ---------- */
IF OBJECT_ID('dbo.RoomTypes') IS NULL
CREATE TABLE dbo.RoomTypes (
    Id           INT IDENTITY(1,1) CONSTRAINT PK_RoomTypes PRIMARY KEY,
    Name         NVARCHAR(40)  NOT NULL CONSTRAINT UQ_RoomTypes_Name UNIQUE,
    Description  NVARCHAR(300) NOT NULL
);
GO

/* ---------- Rooms ---------- */
IF OBJECT_ID('dbo.Rooms') IS NULL
CREATE TABLE dbo.Rooms (
    Id                  INT IDENTITY(1,1) CONSTRAINT PK_Rooms PRIMARY KEY,
    RoomName            NVARCHAR(120)  NOT NULL,
    RoomTypeId          INT            NOT NULL CONSTRAINT FK_Rooms_RoomTypes REFERENCES dbo.RoomTypes(Id),
    City                NVARCHAR(60)   NOT NULL,
    Area                NVARCHAR(80)   NOT NULL,
    Description         NVARCHAR(1000) NOT NULL,
    PricePerNight       DECIMAL(10,2)  NOT NULL CONSTRAINT CK_Rooms_Price CHECK (PricePerNight > 0),
    MaxGuests           TINYINT        NOT NULL CONSTRAINT CK_Rooms_Guests CHECK (MaxGuests BETWEEN 1 AND 12),
    Amenities           NVARCHAR(400)  NULL,   -- comma-separated, e.g. 'Wi-Fi,Air conditioning'
    AvailabilityStatus  NVARCHAR(20)   NOT NULL CONSTRAINT DF_Rooms_Status DEFAULT 'Available'
                        CONSTRAINT CK_Rooms_Status CHECK (AvailabilityStatus IN ('Available','Booked','Maintenance')),
    CreatedAt           DATETIME2      NOT NULL CONSTRAINT DF_Rooms_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Rooms_Search')
    CREATE INDEX IX_Rooms_Search ON dbo.Rooms (AvailabilityStatus, RoomTypeId, PricePerNight) INCLUDE (City, Area, RoomName);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Rooms_Location')
    CREATE INDEX IX_Rooms_Location ON dbo.Rooms (City, Area);
GO

/* ---------- RoomImages ---------- */
IF OBJECT_ID('dbo.RoomImages') IS NULL
CREATE TABLE dbo.RoomImages (
    Id         INT IDENTITY(1,1) CONSTRAINT PK_RoomImages PRIMARY KEY,
    RoomId     INT           NOT NULL CONSTRAINT FK_RoomImages_Rooms REFERENCES dbo.Rooms(Id) ON DELETE CASCADE,
    ImageUrl   NVARCHAR(400) NOT NULL,   -- a path under wwwroot or a full https:// URL
    Caption    NVARCHAR(120) NULL,
    SortOrder  INT           NOT NULL CONSTRAINT DF_RoomImages_Sort DEFAULT 0,
    IsPrimary  BIT           NOT NULL CONSTRAINT DF_RoomImages_Primary DEFAULT 0
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_RoomImages_Room')
    CREATE INDEX IX_RoomImages_Room ON dbo.RoomImages (RoomId, SortOrder);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_RoomImages_OnePrimary')
    CREATE UNIQUE INDEX UX_RoomImages_OnePrimary ON dbo.RoomImages (RoomId) WHERE IsPrimary = 1;
GO

/* ---------- Multi-criteria search (FR-03). NULL parameter = "do not filter on this". ---------- */
CREATE OR ALTER PROCEDURE dbo.usp_SearchRooms
    @Location    NVARCHAR(120) = NULL,   -- matches City, Area or "Area, City" (case-insensitive, partial)
    @RoomTypeId  INT           = NULL,
    @MaxPrice    DECIMAL(10,2) = NULL,
    @Status      NVARCHAR(20)  = NULL,   -- Available | Booked | Maintenance
    @Sort        NVARCHAR(20)  = 'featured'   -- featured | price_asc | price_desc
AS
BEGIN
    SET NOCOUNT ON;
    SELECT r.Id, r.RoomName, r.RoomTypeId, t.Name AS RoomTypeName, r.City, r.Area,
           r.PricePerNight, r.MaxGuests, r.AvailabilityStatus, cover.ImageUrl AS CoverUrl
    FROM dbo.Rooms r
    JOIN dbo.RoomTypes t ON t.Id = r.RoomTypeId
    OUTER APPLY (SELECT TOP 1 i.ImageUrl FROM dbo.RoomImages i
                 WHERE i.RoomId = r.Id ORDER BY i.IsPrimary DESC, i.SortOrder, i.Id) cover
    WHERE (@Location   IS NULL OR CHARINDEX(@Location, CONCAT(r.Area, ', ', r.City)) > 0)
      AND (@RoomTypeId IS NULL OR r.RoomTypeId = @RoomTypeId)
      AND (@MaxPrice   IS NULL OR r.PricePerNight <= @MaxPrice)
      AND (@Status     IS NULL OR r.AvailabilityStatus = @Status)
    ORDER BY CASE WHEN @Sort = 'price_desc' THEN r.PricePerNight END DESC,
             CASE WHEN @Sort = 'price_asc'  THEN r.PricePerNight END ASC,
             r.Id
    OPTION (RECOMPILE);
END
GO

/* ---------- Sample data (inserted only into empty tables) ---------- */
IF NOT EXISTS (SELECT 1 FROM dbo.RoomTypes)
BEGIN
    SET IDENTITY_INSERT dbo.RoomTypes ON;
    INSERT INTO dbo.RoomTypes (Id, Name, Description) VALUES
        (1, N'Single', N'One bed for one guest. Private, quiet and the best value for solo travellers.'),
        (2, N'Double', N'One double or queen bed for two guests.'),
        (3, N'Twin', N'Two separate single beds. Ideal for friends and colleagues travelling together.'),
        (4, N'Deluxe', N'A larger room with premium bedding, extra seating and upgraded amenities.'),
        (5, N'Suite', N'A multi-room layout with a separate living area, often with a kitchen and a view.'),
        (6, N'Shared', N'A single bed in a shared dorm. Lowest price and a social atmosphere.');
    SET IDENTITY_INSERT dbo.RoomTypes OFF;
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Rooms)
BEGIN
    SET IDENTITY_INSERT dbo.Rooms ON;
    INSERT INTO dbo.Rooms (Id, RoomName, RoomTypeId, City, Area, Description, PricePerNight, MaxGuests, Amenities, AvailabilityStatus) VALUES
        (1, N'Gulberg Garden Single', 1, N'Lahore', N'Gulberg III', N'A calm single room on a tree-lined Gulberg street. Firm bed, blackout curtains, a proper work desk and a garden outside the window. Ten minutes from MM Alam Road cafes.', 6500, 1, N'Wi-Fi,Air conditioning,Work desk,Breakfast included,Hot shower', 'Available'),
        (2, N'Walled City Haveli Double', 2, N'Lahore', N'Walled City', N'A restored haveli room with carved wooden doors and a rooftop that looks straight over the old city skyline. Wake up to the call to prayer and a desi breakfast in the courtyard.', 14500, 2, N'Wi-Fi,Air conditioning,Rooftop access,Traditional breakfast,Courtyard', 'Available'),
        (3, N'DHA Phase 5 Twin Retreat', 3, N'Lahore', N'DHA Phase 5', N'Two comfortable single beds in a quiet DHA lane, ideal for friends or colleagues travelling together. Backup power and secure parking come standard.', 11000, 2, N'Wi-Fi,Air conditioning,Smart TV,Backup power,Free parking', 'Booked'),
        (4, N'Model Town Deluxe Courtyard', 4, N'Lahore', N'Model Town', N'A spacious deluxe room opening onto a private courtyard with lemon trees. King bed, a daybed for a third guest and a small kitchenette for chai at any hour.', 21000, 3, N'Wi-Fi,Air conditioning,Private courtyard,Kitchenette,Smart TV,Backup power', 'Available'),
        (5, N'Johar Town Skyline Suite', 5, N'Lahore', N'Johar Town', N'A top-floor suite with a separate living room, full kitchen and floor-to-ceiling views of the city at dusk. Sleeps four with a sofa bed. Best for families and longer stays.', 38500, 4, N'Wi-Fi,Air conditioning,Full kitchen,Living room,Bathtub,Smart TV,Backup power', 'Available'),
        (6, N'Garden Town Hostel Bed', 6, N'Lahore', N'Garden Town', N'A bunk bed in a friendly six-person dorm with privacy curtains, a personal locker and charging point. The common lounge is where travellers trade route tips over chai.', 2500, 1, N'Wi-Fi,Air conditioning,Locker,Shared kitchen,Common lounge', 'Available'),
        (7, N'Clifton Seaview Suite', 5, N'Karachi', N'Clifton', N'Watch the Arabian Sea from the bed, the living room and the balcony. Two bedrooms-worth of space, a full kitchen and a soaking tub. Sunset from the balcony is the main event.', 52000, 4, N'Wi-Fi,Air conditioning,Sea view,Balcony,Full kitchen,Bathtub,Backup power,Free parking', 'Available'),
        (8, N'DHA Phase 6 Double Studio', 2, N'Karachi', N'DHA Phase 6', N'A bright studio with a queen bed, kitchenette and a sea breeze from the window. Five minutes from Do Darya restaurants and the beach.', 16500, 2, N'Wi-Fi,Air conditioning,Kitchenette,Smart TV,Backup power', 'Available'),
        (9, N'PECHS Single Nook', 1, N'Karachi', N'PECHS', N'A compact single room for solo travellers who need a quiet desk and a good night of sleep. Walking distance to Tariq Road and Dolmen Mall.', 5500, 1, N'Wi-Fi,Air conditioning,Work desk,Hot shower', 'Maintenance'),
        (10, N'DHA Phase 5 Deluxe Loft', 4, N'Karachi', N'DHA Phase 5', N'A two-level loft with a mezzanine bed, a lounge below and tall windows facing the evening skyline. Cafes and boutiques are on the doorstep.', 24500, 3, N'Wi-Fi,Air conditioning,Mezzanine bed,Smart TV,Backup power,Free parking', 'Booked'),
        (11, N'F-7 Markaz Twin Room', 3, N'Islamabad', N'F-7', N'Two beds, soft linen and a view of the Margalla foothills, a short walk from Jinnah Super Market. Breakfast with fresh paratha is included.', 13500, 2, N'Wi-Fi,Air conditioning,Smart TV,Breakfast included,Backup power', 'Available'),
        (12, N'E-11 Margalla Suite', 5, N'Islamabad', N'E-11', N'A two-bedroom suite with a balcony facing the Margalla Hills. Full kitchen, a dining table for six and a quiet living room. Sleeps five.', 44000, 5, N'Wi-Fi,Air conditioning,Mountain view,Full kitchen,Living room,Balcony,Backup power,Free parking', 'Available'),
        (13, N'Blue Area Deluxe Studio', 4, N'Islamabad', N'Blue Area', N'A polished studio for business travel: fast Wi-Fi, a proper desk, a kitchenette and gym access in the same building. Meetings are a short walk away.', 19500, 2, N'Wi-Fi,Air conditioning,Work desk,Kitchenette,Gym access,Backup power', 'Available'),
        (14, N'Bhurban Pine Cottage', 4, N'Murree', N'Bhurban', N'A wooden cottage surrounded by pine forest. A working fireplace, a deep couch and a deck for morning tea. Roads are cleared in winter.', 26000, 4, N'Wi-Fi,Fireplace,Pine forest view,Kitchenette,Free parking,Heater', 'Available'),
        (15, N'Mall Road Twin Attic', 3, N'Murree', N'Mall Road', N'A cosy attic with two beds and a slanted ceiling, one minute from Mall Road. The heater keeps it warm even in January.', 9500, 2, N'Wi-Fi,Heater,Hot shower,Hill view', 'Maintenance'),
        (16, N'Karimabad Valley Double', 2, N'Hunza', N'Karimabad', N'Apricot orchards below, Rakaposhi above. A double room with a terrace, a wood-panelled interior and Hunza breakfast with fresh bread and apricot jam.', 15500, 2, N'Wi-Fi,Heater,Valley view,Breakfast included,Garden terrace', 'Available'),
        (17, N'Upper Kachura Lakeside Suite', 5, N'Skardu', N'Upper Kachura', N'A suite built over the water with a balcony straight onto Upper Kachura Lake. Fireplace, a full kitchen and a chef on request. The best room in the north.', 58000, 4, N'Wi-Fi,Heater,Lake view,Balcony,Fireplace,Full kitchen,Free parking,Breakfast included', 'Available'),
        (18, N'Skardu Bazaar Dorm Bed', 6, N'Skardu', N'Skardu Bazaar', N'A bunk in a trekkers dorm in the heart of Skardu. Heated rooms, lockers and a lounge full of K2 and Deosai stories. Tours can be arranged at the desk.', 3000, 1, N'Wi-Fi,Heater,Locker,Shared kitchen,Common lounge,Trek planning', 'Available'),
        (19, N'Kalam Riverside Single', 1, N'Swat', N'Kalam', N'A simple single room right on the Swat river. Fall asleep to the water, wake up to mist on the pines. Breakfast is served on the riverside deck.', 7500, 1, N'Wi-Fi,Heater,River view,Breakfast included', 'Booked'),
        (20, N'Naran Glacier View Deluxe', 4, N'Naran', N'Naran Bazaar', N'A deluxe room with a balcony facing snow-capped peaks. Warm interior, thick quilts and a 30-minute drive to Saif-ul-Malook.', 23500, 3, N'Wi-Fi,Heater,Mountain view,Balcony,Hot shower,Free parking', 'Available'),
        (21, N'F-10 Backpackers Dorm Bed', 6, N'Islamabad', N'F-10', N'A clean dorm bed with a reading light, power outlet and privacy curtain. The shared kitchen and lounge make it easy to meet people heading north.', 3500, 1, N'Wi-Fi,Air conditioning,Locker,Shared kitchen,Common lounge', 'Available');
    SET IDENTITY_INSERT dbo.Rooms OFF;

    INSERT INTO dbo.RoomImages (RoomId, ImageUrl, Caption, SortOrder, IsPrimary) VALUES
        (1, '/img/rooms/r1-1.svg', N'Bedroom', 1, 1),
        (1, '/img/rooms/r1-2.svg', N'Work desk', 2, 0),
        (1, '/img/rooms/r1-3.svg', N'Bathroom', 3, 0),
        (1, '/img/rooms/r1-4.svg', N'View', 4, 0),
        (2, '/img/rooms/r2-1.svg', N'Bedroom', 1, 1),
        (2, '/img/rooms/r2-2.svg', N'Sitting area', 2, 0),
        (2, '/img/rooms/r2-3.svg', N'Bathroom', 3, 0),
        (2, '/img/rooms/r2-4.svg', N'View', 4, 0),
        (3, '/img/rooms/r3-1.svg', N'Bedroom', 1, 1),
        (3, '/img/rooms/r3-2.svg', N'Sitting area', 2, 0),
        (3, '/img/rooms/r3-3.svg', N'Bathroom', 3, 0),
        (3, '/img/rooms/r3-4.svg', N'View', 4, 0),
        (4, '/img/rooms/r4-1.svg', N'Bedroom', 1, 1),
        (4, '/img/rooms/r4-2.svg', N'Sitting area', 2, 0),
        (4, '/img/rooms/r4-3.svg', N'Bathroom', 3, 0),
        (4, '/img/rooms/r4-4.svg', N'View', 4, 0),
        (5, '/img/rooms/r5-1.svg', N'Bedroom', 1, 1),
        (5, '/img/rooms/r5-2.svg', N'Living room', 2, 0),
        (5, '/img/rooms/r5-3.svg', N'Kitchen and dining', 3, 0),
        (5, '/img/rooms/r5-4.svg', N'Bathroom', 4, 0),
        (5, '/img/rooms/r5-5.svg', N'Balcony view', 5, 0),
        (6, '/img/rooms/r6-1.svg', N'Dorm beds', 1, 1),
        (6, '/img/rooms/r6-2.svg', N'Common lounge', 2, 0),
        (6, '/img/rooms/r6-3.svg', N'Shared bathroom', 3, 0),
        (6, '/img/rooms/r6-4.svg', N'View', 4, 0),
        (7, '/img/rooms/r7-1.svg', N'Bedroom', 1, 1),
        (7, '/img/rooms/r7-2.svg', N'Living room', 2, 0),
        (7, '/img/rooms/r7-3.svg', N'Kitchen and dining', 3, 0),
        (7, '/img/rooms/r7-4.svg', N'Bathroom', 4, 0),
        (7, '/img/rooms/r7-5.svg', N'Balcony view', 5, 0),
        (8, '/img/rooms/r8-1.svg', N'Bedroom', 1, 1),
        (8, '/img/rooms/r8-2.svg', N'Sitting area', 2, 0),
        (8, '/img/rooms/r8-3.svg', N'Bathroom', 3, 0),
        (8, '/img/rooms/r8-4.svg', N'View', 4, 0),
        (9, '/img/rooms/r9-1.svg', N'Bedroom', 1, 1),
        (9, '/img/rooms/r9-2.svg', N'Work desk', 2, 0),
        (9, '/img/rooms/r9-3.svg', N'Bathroom', 3, 0),
        (9, '/img/rooms/r9-4.svg', N'View', 4, 0),
        (10, '/img/rooms/r10-1.svg', N'Bedroom', 1, 1),
        (10, '/img/rooms/r10-2.svg', N'Sitting area', 2, 0),
        (10, '/img/rooms/r10-3.svg', N'Bathroom', 3, 0),
        (10, '/img/rooms/r10-4.svg', N'View', 4, 0),
        (11, '/img/rooms/r11-1.svg', N'Bedroom', 1, 1),
        (11, '/img/rooms/r11-2.svg', N'Sitting area', 2, 0),
        (11, '/img/rooms/r11-3.svg', N'Bathroom', 3, 0),
        (11, '/img/rooms/r11-4.svg', N'View', 4, 0),
        (12, '/img/rooms/r12-1.svg', N'Bedroom', 1, 1),
        (12, '/img/rooms/r12-2.svg', N'Living room', 2, 0),
        (12, '/img/rooms/r12-3.svg', N'Kitchen and dining', 3, 0),
        (12, '/img/rooms/r12-4.svg', N'Bathroom', 4, 0),
        (12, '/img/rooms/r12-5.svg', N'Balcony view', 5, 0),
        (13, '/img/rooms/r13-1.svg', N'Bedroom', 1, 1),
        (13, '/img/rooms/r13-2.svg', N'Sitting area', 2, 0),
        (13, '/img/rooms/r13-3.svg', N'Bathroom', 3, 0),
        (13, '/img/rooms/r13-4.svg', N'View', 4, 0),
        (14, '/img/rooms/r14-1.svg', N'Bedroom', 1, 1),
        (14, '/img/rooms/r14-2.svg', N'Sitting area', 2, 0),
        (14, '/img/rooms/r14-3.svg', N'Bathroom', 3, 0),
        (14, '/img/rooms/r14-4.svg', N'View', 4, 0),
        (15, '/img/rooms/r15-1.svg', N'Bedroom', 1, 1),
        (15, '/img/rooms/r15-2.svg', N'Sitting area', 2, 0),
        (15, '/img/rooms/r15-3.svg', N'Bathroom', 3, 0),
        (15, '/img/rooms/r15-4.svg', N'View', 4, 0),
        (16, '/img/rooms/r16-1.svg', N'Bedroom', 1, 1),
        (16, '/img/rooms/r16-2.svg', N'Sitting area', 2, 0),
        (16, '/img/rooms/r16-3.svg', N'Bathroom', 3, 0),
        (16, '/img/rooms/r16-4.svg', N'View', 4, 0),
        (17, '/img/rooms/r17-1.svg', N'Bedroom', 1, 1),
        (17, '/img/rooms/r17-2.svg', N'Living room', 2, 0),
        (17, '/img/rooms/r17-3.svg', N'Kitchen and dining', 3, 0),
        (17, '/img/rooms/r17-4.svg', N'Bathroom', 4, 0),
        (17, '/img/rooms/r17-5.svg', N'Balcony view', 5, 0),
        (18, '/img/rooms/r18-1.svg', N'Dorm beds', 1, 1),
        (18, '/img/rooms/r18-2.svg', N'Common lounge', 2, 0),
        (18, '/img/rooms/r18-3.svg', N'Shared bathroom', 3, 0),
        (18, '/img/rooms/r18-4.svg', N'View', 4, 0),
        (19, '/img/rooms/r19-1.svg', N'Bedroom', 1, 1),
        (19, '/img/rooms/r19-2.svg', N'Work desk', 2, 0),
        (19, '/img/rooms/r19-3.svg', N'Bathroom', 3, 0),
        (19, '/img/rooms/r19-4.svg', N'View', 4, 0),
        (20, '/img/rooms/r20-1.svg', N'Bedroom', 1, 1),
        (20, '/img/rooms/r20-2.svg', N'Sitting area', 2, 0),
        (20, '/img/rooms/r20-3.svg', N'Bathroom', 3, 0),
        (20, '/img/rooms/r20-4.svg', N'View', 4, 0),
        (21, '/img/rooms/r21-1.svg', N'Dorm beds', 1, 1),
        (21, '/img/rooms/r21-2.svg', N'Common lounge', 2, 0),
        (21, '/img/rooms/r21-3.svg', N'Shared bathroom', 3, 0),
        (21, '/img/rooms/r21-4.svg', N'View', 4, 0);
END
GO

/* ============================================================================
   Module 3: bookings and payments  (safe to run again)
   A stay is [CheckIn, CheckOut): the guest leaves on the CheckOut morning, so one stay
   can end the day another begins. Two CONFIRMED stays of one room overlap when
       a.CheckIn < b.CheckOut  AND  a.CheckOut > b.CheckIn
   ========================================================================== */
IF OBJECT_ID('dbo.Bookings') IS NULL
CREATE TABLE dbo.Bookings (
    Id            INT IDENTITY(1001,1) CONSTRAINT PK_Bookings PRIMARY KEY,
    UserId        INT           NOT NULL CONSTRAINT FK_Bookings_Users REFERENCES dbo.Users(Id),
    RoomId        INT           NOT NULL CONSTRAINT FK_Bookings_Rooms REFERENCES dbo.Rooms(Id),
    CheckIn       DATE          NOT NULL,
    CheckOut      DATE          NOT NULL,
    Guests        INT           NOT NULL CONSTRAINT CK_Bookings_Guests CHECK (Guests BETWEEN 1 AND 20),
    PricePerNight DECIMAL(10,2) NOT NULL CONSTRAINT CK_Bookings_Price CHECK (PricePerNight > 0),   -- price at booking time
    TotalAmount   DECIMAL(12,2) NOT NULL,                                                         -- nights x PricePerNight
    Status        NVARCHAR(20)  NOT NULL CONSTRAINT DF_Bookings_Status DEFAULT 'Confirmed'
                  CONSTRAINT CK_Bookings_Status CHECK (Status IN ('Pending','Confirmed','Cancelled')),
    CreatedAt     DATETIME2     NOT NULL CONSTRAINT DF_Bookings_Created DEFAULT SYSUTCDATETIME(),
    CancelledAt   DATETIME2     NULL,
    CONSTRAINT CK_Bookings_Dates CHECK (CheckOut > CheckIn),
    CONSTRAINT CK_Bookings_Length CHECK (DATEDIFF(DAY, CheckIn, CheckOut) <= 30)
);
GO
/* Upgrade Bookings status check constraint if created by Module 3 without 'Pending'. */
DECLARE @bkCk sysname = (SELECT TOP 1 name FROM sys.check_constraints
                         WHERE parent_object_id = OBJECT_ID('dbo.Bookings')
                           AND definition NOT LIKE '%Pending%' AND definition LIKE '%Confirmed%');
IF @bkCk IS NOT NULL
BEGIN
    EXEC('ALTER TABLE dbo.Bookings DROP CONSTRAINT ' + @bkCk);
    ALTER TABLE dbo.Bookings ADD CONSTRAINT CK_Bookings_Status CHECK (Status IN ('Pending','Confirmed','Cancelled'));
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Bookings_RoomDates')
    CREATE INDEX IX_Bookings_RoomDates ON dbo.Bookings (RoomId, CheckIn, CheckOut) INCLUDE (Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Bookings_User')
    CREATE INDEX IX_Bookings_User ON dbo.Bookings (UserId, CheckIn DESC);
GO

/* One payment record per booking. Status moves Pending -> Paid -> Refunded. */
IF OBJECT_ID('dbo.Payments') IS NULL
CREATE TABLE dbo.Payments (
    Id             INT IDENTITY(1,1) CONSTRAINT PK_Payments PRIMARY KEY,
    BookingId      INT           NOT NULL CONSTRAINT FK_Payments_Bookings REFERENCES dbo.Bookings(Id),
    Amount         DECIMAL(12,2) NOT NULL CONSTRAINT CK_Payments_Amount CHECK (Amount > 0),
    Method         NVARCHAR(20)  NOT NULL CONSTRAINT CK_Payments_Method CHECK (Method IN ('Card','PayAtProperty')),
    Status         NVARCHAR(20)  NOT NULL CONSTRAINT CK_Payments_Status CHECK (Status IN ('Pending','Paid','Refunded')),
    PaidAt         DATETIME2     NULL,
    RefundedAt     DATETIME2     NULL,
    TransactionRef NVARCHAR(40)  NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Payments_Booking')
    CREATE UNIQUE INDEX UX_Payments_Booking ON dbo.Payments (BookingId);
GO

/* Create a booking + its payment atomically. The UPDLOCK on the room row makes concurrent bookings for the SAME
   room queue up, so the overlap check below can never be raced by a second guest. */
CREATE OR ALTER PROCEDURE dbo.usp_CreateBooking
    @UserId INT, @RoomId INT, @CheckIn DATE, @CheckOut DATE, @Guests INT,
    @Method NVARCHAR(20), @BookingId INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    IF @CheckOut <= @CheckIn THROW 50005, N'Check-out must be at least one day after check-in.', 1;

    BEGIN TRAN;
    DECLARE @Price DECIMAL(10,2), @Max INT, @RoomStatus NVARCHAR(20);
    SELECT @Price = PricePerNight, @Max = MaxGuests, @RoomStatus = AvailabilityStatus
    FROM dbo.Rooms WITH (UPDLOCK, HOLDLOCK) WHERE Id = @RoomId;

    IF @Price IS NULL            THROW 50004, N'Room not found.', 1;
    IF @RoomStatus <> 'Available' THROW 50002, N'This room isn''t open for booking right now.', 1;
    IF @Guests > @Max            THROW 50003, N'Too many guests for this room.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Bookings
               WHERE RoomId = @RoomId AND Status IN ('Pending','Confirmed') AND CheckIn < @CheckOut AND CheckOut > @CheckIn)
        THROW 50001, N'These dates overlap an existing reservation for this room.', 1;

    DECLARE @Total DECIMAL(12,2) = @Price * DATEDIFF(DAY, @CheckIn, @CheckOut);
    DECLARE @InitStatus NVARCHAR(20) = CASE WHEN @Method = 'Card' THEN 'Confirmed' ELSE 'Pending' END;
    INSERT dbo.Bookings (UserId, RoomId, CheckIn, CheckOut, Guests, PricePerNight, TotalAmount, Status)
    VALUES (@UserId, @RoomId, @CheckIn, @CheckOut, @Guests, @Price, @Total, @InitStatus);
    SET @BookingId = SCOPE_IDENTITY();

    INSERT dbo.Payments (BookingId, Amount, Method, Status, PaidAt, TransactionRef)
    VALUES (@BookingId, @Total, @Method,
            CASE WHEN @Method = 'Card' THEN 'Paid' ELSE 'Pending' END,
            CASE WHEN @Method = 'Card' THEN SYSUTCDATETIME() END,
            CASE WHEN @Method = 'Card' THEN CONCAT('TXN-', @BookingId, '-', ABS(CHECKSUM(NEWID())) % 100000) END);
    COMMIT;
END
GO

/* Cancel: booking -> Cancelled (its dates are free again, because only Confirmed rows block a room)
   and a Paid payment -> Refunded, in one transaction. Only the owner can cancel, and only before check-in. */
CREATE OR ALTER PROCEDURE dbo.usp_CancelBooking
    @BookingId INT, @UserId INT, @Today DATE
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Owner INT, @Status NVARCHAR(20), @CheckIn DATE;
    SELECT @Owner = UserId, @Status = Status, @CheckIn = CheckIn
    FROM dbo.Bookings WITH (UPDLOCK, HOLDLOCK) WHERE Id = @BookingId;

    IF @Owner IS NULL OR @Owner <> @UserId THROW 50011, N'Reservation not found.', 1;
    IF @Status = 'Cancelled'               THROW 50012, N'This reservation is already cancelled.', 1;
    IF @CheckIn <= @Today                  THROW 50013, N'Stays that have started or finished can''t be cancelled online.', 1;

    UPDATE dbo.Bookings SET Status = 'Cancelled', CancelledAt = SYSUTCDATETIME() WHERE Id = @BookingId;
    UPDATE dbo.Payments SET Status = 'Refunded', RefundedAt = SYSUTCDATETIME() WHERE BookingId = @BookingId AND Status = 'Paid';
    COMMIT;
END
GO

/* ============================================================================
   Modules 4 & 5: Guest Hospitality Services & Admin Control Panel (FR-07 to FR-10)
   Completes all 11 normalized tables: LaundryRequests, CleaningRequests,
   MenuItems, FoodOrders, and FoodOrderItems.
   ========================================================================== */

/* ---------- 7. LaundryRequests (FR-07) ---------- */
IF OBJECT_ID('dbo.LaundryRequests') IS NULL
CREATE TABLE dbo.LaundryRequests (
    Id             INT IDENTITY(1,1) CONSTRAINT PK_LaundryRequests PRIMARY KEY,
    BookingId      INT           NOT NULL CONSTRAINT FK_LaundryRequests_Bookings REFERENCES dbo.Bookings(Id),
    UserId         INT           NOT NULL CONSTRAINT FK_LaundryRequests_Users REFERENCES dbo.Users(Id),
    RequestDate    DATE          NOT NULL,
    Details        NVARCHAR(600) NOT NULL,
    RequestStatus  NVARCHAR(20)  NOT NULL CONSTRAINT DF_LaundryRequests_Status DEFAULT 'Pending'
                   CONSTRAINT CK_LaundryRequests_Status CHECK (RequestStatus IN ('Pending','InProgress','Completed','Cancelled')),
    CreatedAt      DATETIME2     NOT NULL CONSTRAINT DF_LaundryRequests_Created DEFAULT SYSUTCDATETIME(),
    UpdatedAt      DATETIME2     NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_LaundryRequests_User')
    CREATE INDEX IX_LaundryRequests_User ON dbo.LaundryRequests (UserId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_LaundryRequests_Booking')
    CREATE INDEX IX_LaundryRequests_Booking ON dbo.LaundryRequests (BookingId);
GO

/* ---------- 8. CleaningRequests (FR-08) ---------- */
IF OBJECT_ID('dbo.CleaningRequests') IS NULL
CREATE TABLE dbo.CleaningRequests (
    Id                 INT IDENTITY(1,1) CONSTRAINT PK_CleaningRequests PRIMARY KEY,
    BookingId          INT           NOT NULL CONSTRAINT FK_CleaningRequests_Bookings REFERENCES dbo.Bookings(Id),
    UserId             INT           NOT NULL CONSTRAINT FK_CleaningRequests_Users REFERENCES dbo.Users(Id),
    PreferredDateTime  DATETIME2     NOT NULL,
    Notes              NVARCHAR(500) NULL,
    RequestStatus      NVARCHAR(20)  NOT NULL CONSTRAINT DF_CleaningRequests_Status DEFAULT 'Pending'
                       CONSTRAINT CK_CleaningRequests_Status CHECK (RequestStatus IN ('Pending','InProgress','Completed','Cancelled')),
    CreatedAt          DATETIME2     NOT NULL CONSTRAINT DF_CleaningRequests_Created DEFAULT SYSUTCDATETIME(),
    UpdatedAt          DATETIME2     NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CleaningRequests_User')
    CREATE INDEX IX_CleaningRequests_User ON dbo.CleaningRequests (UserId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CleaningRequests_Booking')
    CREATE INDEX IX_CleaningRequests_Booking ON dbo.CleaningRequests (BookingId);
GO

/* ---------- 9. MenuItems (FR-09, FR-10) ---------- */
IF OBJECT_ID('dbo.MenuItems') IS NULL
CREATE TABLE dbo.MenuItems (
    Id                  INT IDENTITY(1,1) CONSTRAINT PK_MenuItems PRIMARY KEY,
    ItemName            NVARCHAR(120) NOT NULL,
    Description         NVARCHAR(400) NOT NULL,
    Price               DECIMAL(10,2) NOT NULL CONSTRAINT CK_MenuItems_Price CHECK (Price > 0),
    Category            NVARCHAR(50)  NOT NULL,
    AvailabilityStatus  NVARCHAR(20)  NOT NULL CONSTRAINT DF_MenuItems_Status DEFAULT 'Available'
                        CONSTRAINT CK_MenuItems_Status CHECK (AvailabilityStatus IN ('Available','Unavailable')),
    CreatedAt           DATETIME2     NOT NULL CONSTRAINT DF_MenuItems_Created DEFAULT SYSUTCDATETIME()
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_MenuItems_Category')
    CREATE INDEX IX_MenuItems_Category ON dbo.MenuItems (Category, AvailabilityStatus);
GO

/* ---------- 10. FoodOrders (FR-09, FR-10) ---------- */
IF OBJECT_ID('dbo.FoodOrders') IS NULL
CREATE TABLE dbo.FoodOrders (
    Id             INT IDENTITY(1,1) CONSTRAINT PK_FoodOrders PRIMARY KEY,
    BookingId      INT           NOT NULL CONSTRAINT FK_FoodOrders_Bookings REFERENCES dbo.Bookings(Id),
    UserId         INT           NOT NULL CONSTRAINT FK_FoodOrders_Users REFERENCES dbo.Users(Id),
    OrderDateTime  DATETIME2     NOT NULL CONSTRAINT DF_FoodOrders_OrderDate DEFAULT SYSUTCDATETIME(),
    DeliveryRoom   NVARCHAR(120) NOT NULL,
    TotalAmount    DECIMAL(12,2) NOT NULL CONSTRAINT CK_FoodOrders_Total CHECK (TotalAmount > 0),
    OrderStatus    NVARCHAR(30)  NOT NULL CONSTRAINT DF_FoodOrders_Status DEFAULT 'Pending'
                   CONSTRAINT CK_FoodOrders_Status CHECK (OrderStatus IN ('Pending','Preparing','Out for Delivery','Delivered','Cancelled')),
    Notes          NVARCHAR(400) NULL,
    UpdatedAt      DATETIME2     NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_FoodOrders_User')
    CREATE INDEX IX_FoodOrders_User ON dbo.FoodOrders (UserId, OrderDateTime DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_FoodOrders_Booking')
    CREATE INDEX IX_FoodOrders_Booking ON dbo.FoodOrders (BookingId);
GO

/* ---------- 11. FoodOrderItems (M:N junction between FoodOrders and MenuItems) ---------- */
IF OBJECT_ID('dbo.FoodOrderItems') IS NULL
CREATE TABLE dbo.FoodOrderItems (
    Id           INT IDENTITY(1,1) CONSTRAINT PK_FoodOrderItems PRIMARY KEY,
    FoodOrderId  INT           NOT NULL CONSTRAINT FK_FoodOrderItems_FoodOrders REFERENCES dbo.FoodOrders(Id) ON DELETE CASCADE,
    MenuItemId   INT           NOT NULL CONSTRAINT FK_FoodOrderItems_MenuItems REFERENCES dbo.MenuItems(Id),
    Quantity     INT           NOT NULL CONSTRAINT CK_FoodOrderItems_Qty CHECK (Quantity BETWEEN 1 AND 50),
    UnitPrice    DECIMAL(10,2) NOT NULL CONSTRAINT CK_FoodOrderItems_Price CHECK (UnitPrice > 0),
    Subtotal     DECIMAL(12,2) NOT NULL CONSTRAINT CK_FoodOrderItems_Subtotal CHECK (Subtotal > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_FoodOrderItems_Order')
    CREATE INDEX IX_FoodOrderItems_Order ON dbo.FoodOrderItems (FoodOrderId);
GO

/* ---------- Admin stored procedures for Module 5 (FR-10) ---------- */
CREATE OR ALTER PROCEDURE dbo.usp_ApproveBooking
    @BookingId INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @RoomId INT, @Status NVARCHAR(20), @CheckIn DATE, @CheckOut DATE;
    SELECT @RoomId = RoomId, @Status = Status, @CheckIn = CheckIn, @CheckOut = CheckOut
    FROM dbo.Bookings WITH (UPDLOCK, HOLDLOCK) WHERE Id = @BookingId;

    IF @RoomId IS NULL          THROW 50021, N'Booking not found.', 1;
    IF @Status = 'Confirmed'    THROW 50022, N'This booking is already confirmed.', 1;
    IF @Status = 'Cancelled'    THROW 50023, N'Cancelled bookings cannot be approved.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Bookings
               WHERE RoomId = @RoomId AND Id <> @BookingId AND Status = 'Confirmed'
                 AND CheckIn < @CheckOut AND CheckOut > @CheckIn)
        THROW 50024, N'Cannot approve: dates overlap another confirmed booking.', 1;

    UPDATE dbo.Bookings SET Status = 'Confirmed' WHERE Id = @BookingId;
    COMMIT;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_AdminCancelBooking
    @BookingId INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Status NVARCHAR(20);
    SELECT @Status = Status FROM dbo.Bookings WITH (UPDLOCK, HOLDLOCK) WHERE Id = @BookingId;

    IF @Status IS NULL       THROW 50021, N'Booking not found.', 1;
    IF @Status = 'Cancelled' THROW 50025, N'This booking is already cancelled.', 1;

    UPDATE dbo.Bookings SET Status = 'Cancelled', CancelledAt = SYSUTCDATETIME() WHERE Id = @BookingId;
    UPDATE dbo.Payments SET Status = 'Refunded', RefundedAt = SYSUTCDATETIME() WHERE BookingId = @BookingId AND Status = 'Paid';
    COMMIT;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_SetPrimaryRoomImage
    @RoomId INT,
    @ImageId INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    BEGIN TRAN;
    IF NOT EXISTS (SELECT 1 FROM dbo.RoomImages WHERE Id = @ImageId AND RoomId = @RoomId)
        THROW 50031, N'Room image not found.', 1;
    UPDATE dbo.RoomImages SET IsPrimary = 0 WHERE RoomId = @RoomId AND IsPrimary = 1;
    UPDATE dbo.RoomImages SET IsPrimary = 1 WHERE Id = @ImageId AND RoomId = @RoomId;
    COMMIT;
END
GO

/* ---------- Sample MenuItems (seeded once when table is empty) ---------- */
IF NOT EXISTS (SELECT 1 FROM dbo.MenuItems)
BEGIN
    SET IDENTITY_INSERT dbo.MenuItems ON;
    INSERT INTO dbo.MenuItems (Id, ItemName, Description, Price, Category, AvailabilityStatus) VALUES
        (1,  N'Lahori Nashta Platter', N'Two flaky parathas, spiced chickpea curry, herb omelette and sweet lassi.', 950, N'Breakfast', 'Available'),
        (2,  N'Continental Morning Tray', N'Warm butter croissant, poached eggs, seasonal fruit bowl and brewed coffee.', 1150, N'Breakfast', 'Available'),
        (3,  N'Saffron Kashmiri Chai & Bun', N'Slow-simmered pink chai topped with crushed pistachios and toasted brioche.', 520, N'Breakfast', 'Available'),
        (4,  N'Chicken Makhani Handi', N'Slow-cooked tomato butter chicken served with two garlic naan and mint chutney.', 1650, N'Mains', 'Available'),
        (5,  N'Smoked Mutton Karahi (Half)', N'Wok-seared mutton with ginger juliennes, green chillies and tandoori roti.', 2450, N'Mains', 'Available'),
        (6,  N'Herb Grilled Salmon Bowl', N'Pan-seared fillet over saffron basmati rice, charred vegetables and lemon butter.', 2850, N'Mains', 'Available'),
        (7,  N'Truffle Club Sandwich', N'Toasted sourdough layered with roasted chicken, cheddar, fried egg and fries.', 1100, N'Snacks', 'Available'),
        (8,  N'Crispy Masala Fries & Wings', N'Six honey-garlic chicken wings paired with spiced shoestring fries.', 980, N'Snacks', 'Available'),
        (9,  N'Artisanal Samosa Trio', N'Flaky pastry pockets stuffed with spiced potato and peas, tamarind dip.', 480, N'Snacks', 'Unavailable'),
        (10, N'Fresh Mint Margarita', N'Chilled crushed mint, fresh lime and sparkling soda over ice.', 390, N'Beverages', 'Available'),
        (11, N'Single-Origin Iced Latte', N'Double espresso poured over cold milk and light vanilla cream.', 560, N'Beverages', 'Available'),
        (12, N'Warm Pistachio Kunafa', N'Crisp golden kataifi pastry with sweet cream, rose syrup and roasted pistachios.', 890, N'Desserts', 'Available');
    SET IDENTITY_INSERT dbo.MenuItems OFF;
END
GO
