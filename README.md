# Solène Stays — room booking (C# OOP + SQL Server)

Modules 1 and 2: sign up, login with 2FA (code sent by email), role-based routing, room catalog with multi-criteria search, room detail gallery.
Module 3: bookings and payments (date pickers, no double-booking, tariff, payment status, My bookings, cancel).

## Run it (one machine)
1. Install the .NET 8 SDK and SQL Server Express (or LocalDB).
2. Run `Sql/schema.sql` on your SQL Server (SSMS, Azure Data Studio or the VS Code mssql extension).
   It is safe to run again, and it upgrades a database from the first version (Manager/Owner become Customer/Admin).
3. Set `ConnectionStrings:Default` in `appsettings.json` to your server.
4. In this folder: `dotnet run`, then open the URL it prints.

Demo accounts (password `Solene@123`): `customer@solene.com` (Customer), `admin@solene.com` (Admin).
Guests can sign up with "Create an account"; that always creates a Customer. Admin accounts are created by the system owner only.
Verification codes are emailed (see "Real OTP emails" below). Until email is set up, the code shows in a bottom-right "Demo inbox" box so the app still runs.

## Real OTP emails
1. Copy `appsettings.Local.example.json` to `appsettings.Local.json` (same folder) and fill in your details. Never share or commit that file.
2. Gmail setup: turn on 2-Step Verification, then create an **App Password** at myaccount.google.com/apppasswords. Paste the 16 letters as `Password` (no spaces). Your normal Gmail password will not work.
3. The seeded demo accounts (`customer@solene.com`, `admin@solene.com`) have fake addresses, so set `TestRecipient` to your own inbox. Every code is then delivered to you, with the account name in the subject. Remove `TestRecipient` when real users sign up with their own emails.
4. Run `dotnet run`. Sign in; the code arrives in the inbox (check spam the first time). When email works, the Demo inbox box no longer appears and the code is never sent to the browser.

Codes always go to the email on the account, even when someone signs in by phone number. Text messages (SMS) are not supported.

## What each role sees
| Role | After login | Can do |
|---|---|---|
| Customer | `#/rooms` | Search and filter rooms, open a room, browse its photo gallery |
| Admin | `#/admin` | Inventory totals, every room in a list, change availability (Available / Booked / Maintenance) |

The role lives in a signed cookie set by the server. A customer who opens `#/admin` is sent back to `#/rooms`, and `/api/admin/*` answers 403 for anyone who is not an Admin.

## Project layout
- `Models/User.cs` — `User` (abstract), `Customer`, `Admin`. Each role decides its own `HomeRoute` and `CanManageInventory`.
- `Models/Room.cs` — `Room`, `RoomType`, `RoomImage`, `AvailabilityStatus`, search criteria.
- `Data/RoomRepository.cs` — SQL access; search calls `dbo.usp_SearchRooms`.
- `Services/RoomCatalogService.cs` — validation and the JSON shapes sent to the browser.
- `Sql/schema.sql` — tables Users, RoomTypes, Rooms, RoomImages, the search procedure and 21 sample rooms. `Sql/queries.sql` — the same queries to run by hand.
- `wwwroot/index.html` — login and sign up. `wwwroot/js/app.js` — customer catalog, admin inventory and the room drawer.

## Room photos
The sample rooms use illustrated photos in `wwwroot/img/rooms/` so the project works offline. To use real photos, copy your JPGs into `wwwroot/img/rooms/` (or host them anywhere) and update the table:
`UPDATE dbo.RoomImages SET ImageUrl = '/img/rooms/my-room.jpg' WHERE Id = 1;`
Each room can have as many images as you like. The one with `IsPrimary = 1` is the cover on the cards.

## Prices
Prices are stored as numbers in PKR and shown as `Rs 14,500`. To change the currency label, edit the `rs` function at the top of `wwwroot/js/app.js`.

## Let team members see it (same Wi-Fi)
1. On the host PC: `dotnet run --urls http://0.0.0.0:5000`. Allow the Windows Firewall prompt (Private networks).
2. Find the host's IPv4 address with `ipconfig`.
3. Members open `http://<host-ip>:5000` in a browser. Everyone shares the host's database.

## Module 3: bookings and payments
**Update an existing database first:** run `Sql/schema.sql` again. It is safe to repeat and only adds the new `Bookings` and `Payments` tables and two stored procedures. Then `dotnet run`; sample bookings are added on first start.

**Try it (sign in as `customer@solene.com`, password `Solene@123`)**
1. Open **My bookings**: a past stay, a stay in progress, an upcoming stay with payment pending, and a cancelled stay that was refunded.
2. Open **Gulberg Garden Single** (room 1) and choose dates 5 to 9 days from today. You get the overlap error, because another guest already holds those dates. The "Already reserved" chips show which.
3. Pick free dates, choose Card or Pay at the property, and press **Reserve**. A confirmation shows the reference, nights x price, total and payment status.
4. In **My bookings**, cancel an upcoming stay. Its status becomes Cancelled, a paid payment becomes Refunded, and the dates are free for others again.

**Rules (all enforced in C# and again in SQL)**
- Check-out must be after check-in, check-in can't be in the past, at most 30 nights, guests can't exceed the room's capacity.
- A stay is [check-in, check-out): one guest may leave the morning another arrives. Overlap means `a.CheckIn < b.CheckOut AND a.CheckOut > b.CheckIn`.
- Only rooms marked **Available** can be booked. Dates, not the admin's status flag, decide whether a room is free on a given night.
- Total = nights x price per night. The price is copied onto the booking, so later price changes don't alter old bookings.
- Payment: Card is Paid at once (demo, no real charge), Pay at the property is Pending. Cancelling a Paid booking marks it Refunded. Only stays that haven't started can be cancelled, and only by their owner.

**Files:** `Models/Booking.cs` (`Booking`, `Payment`, `StayPeriod`), `Data/BookingRepository.cs`, `Services/BookingService.cs`, `wwwroot/js/bookings.js`. SQL: end of `Sql/schema.sql` (tables, `usp_CreateBooking`, `usp_CancelBooking`) and queries 6 to 12 in `Sql/queries.sql`.

## Modules 4 & 5: Guest Hospitality Services & Admin Control Panel (FR-07 to FR-10)
Run `Sql/schema.sql` to add the 5 hospitality tables (`LaundryRequests`, `CleaningRequests`, `MenuItems`, `FoodOrders`, `FoodOrderItems`) and Admin stored procedures (`usp_ApproveBooking`, `usp_AdminCancelBooking`, `usp_SetPrimaryRoomImage`), completing all 11 normalized tables from the proposal.

- **Guest Services (`#/services`)** for active confirmed bookings:
  - **Laundry Request (FR-07):** submit pickup date + garment details and track live status (`Pending`, `InProgress`, `Completed`, `Cancelled`).
  - **Room Cleaning Request (FR-08):** schedule preferred date/time + notes and track status.
  - **Food Delivery (FR-09):** browse categorized `MenuItems`, adjust quantities with auto-calculated line subtotals and `TotalAmount`, place room delivery order, and track live status (`Pending` → `Preparing` → `Out for Delivery` → `Delivered`, or `Cancelled`).
- **Admin Control Panel (`#/admin`, FR-10):**
  - **Rooms & Images:** add/edit rooms and manage room gallery photos (add, set primary cover, delete).
  - **Bookings:** view all reservations, approve `Pending` bookings, or cancel bookings (with automatic `Paid` → `Refunded` transition).
  - **Food Menu:** toggle `MenuItem` availability (`Available` / `Unavailable`) and add new dishes.
  - **Service Queue:** advance `LaundryRequest`, `CleaningRequest`, and `FoodOrder` statuses or cancel open requests.

**New files:** `Models/HospitalityCommon.cs` (`GuestServiceRequest`), `Models/LaundryRequest.cs`, `Models/CleaningRequest.cs`, `Models/MenuItem.cs`, `Models/FoodOrderItem.cs`, `Models/FoodOrder.cs`, `Data/HospitalityRepository.cs`, `Services/HospitalityService.cs`, `wwwroot/js/services.js`, `wwwroot/js/admin.js`.
