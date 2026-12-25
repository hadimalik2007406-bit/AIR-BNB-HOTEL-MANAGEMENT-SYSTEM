# Running Solène Stays on Supabase (PostgreSQL)

Same app, same C# classes, same pages. Only the database moved from SQL Server to Supabase.

1. Supabase project: `solene-stays` (ref `iwajzfucbjafnhmrpwhf`). The 11 tables, 6 procedures and sample data are already created.
2. Get your database password: Supabase dashboard > Project Settings > Database > Reset database password.
3. Copy `appsettings.Local.example.json` to `appsettings.Local.json` (it is git-ignored) and put the password in `ConnectionStrings:Default`.
   If the host does not connect, copy the "Session pooler" string from Dashboard > Connect.
4. Install the .NET 8 SDK, then run `dotnet run` in this folder. The first start creates the demo accounts (customer@solene.com, admin@solene.com, hamza@solene.com, password `Solene@123`) and sample bookings and requests.
5. Room photos: upload to Storage bucket `property-images`, copy the public URL, and paste it as an image URL in the Admin panel.

Files: `Sql/schema.postgres.sql` and `Sql/seed.postgres.sql` recreate the database from scratch. `Data/SqlCompat.cs` is the small adapter that keeps the repositories unchanged.
