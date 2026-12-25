namespace Solene.Models;

public enum UserRole { Customer, Admin }

/// <summary>Base type for every account. Subclasses define role-specific behaviour (polymorphism).</summary>
public abstract class User
{
    public int Id { get; init; }
    public string FullName { get; init; } = "";
    public string Email { get; init; } = "";
    public string? Phone { get; init; }
    public string PasswordHash { get; init; } = "";

    public abstract UserRole Role { get; }
    public abstract string WorkspaceName { get; }
    /// <summary>Where the browser lands after sign-in. The server decides, so the UI never guesses by role.</summary>
    public abstract string HomeRoute { get; }
    public abstract bool CanManageInventory { get; }

    public string MaskedEmail()
    {
        var at = Email.IndexOf('@');
        return at <= 1 ? Email : $"{Email[0]}{new string('*', at - 1)}{Email[at..]}";
    }

    public string MaskedPhone() =>
        string.IsNullOrEmpty(Phone) || Phone.Length < 4 ? MaskedEmail()
            : $"{new string('*', Phone.Length - 3)}{Phone[^3..]}";

    // Factory: callers never need to know which subclass they get.
    public static User Create(UserRole role, int id, string name, string email, string? phone, string hash) =>
        role == UserRole.Admin
            ? new Admin    { Id = id, FullName = name, Email = email, Phone = phone, PasswordHash = hash }
            : new Customer { Id = id, FullName = name, Email = email, Phone = phone, PasswordHash = hash };
}

/// <summary>A guest who browses and books rooms.</summary>
public sealed class Customer : User
{
    public override UserRole Role => UserRole.Customer;
    public override string WorkspaceName => "Find and book your stay";
    public override string HomeRoute => "#/rooms";
    public override bool CanManageInventory => false;
}

/// <summary>Staff who manage the room inventory and availability.</summary>
public sealed class Admin : User
{
    public override UserRole Role => UserRole.Admin;
    public override string WorkspaceName => "Room inventory and availability";
    public override string HomeRoute => "#/admin";
    public override bool CanManageInventory => true;
}
