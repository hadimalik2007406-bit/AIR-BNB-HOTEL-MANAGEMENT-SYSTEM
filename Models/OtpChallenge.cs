namespace Solene.Models;

public sealed class OtpChallenge
{
    public const int MaxAttempts = 5;

    public Guid Id { get; init; } = Guid.NewGuid();
    public int UserId { get; init; }
    public string CodeHash { get; init; } = "";
    public DateTime ExpiresAtUtc { get; init; }
    public int Attempts { get; set; }
    public bool Consumed { get; set; }

    public bool IsUsable => !Consumed && Attempts < MaxAttempts && DateTime.UtcNow < ExpiresAtUtc;
}
