using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Solene.Data;
using Solene.Models;

namespace Solene.Services;

public sealed class AuthException : ApiException
{
    public AuthException(string message, int status = 400) : base(message, status) { }
}

/// <summary>DemoCode is only filled when email is NOT configured (local development fallback).</summary>
public sealed record OtpIssued(Guid ChallengeId, string Destination, string? DemoCode);
public sealed record AuthResult(int Id, string Email, string FullName, string Role, string Workspace, string HomeRoute);

public interface IAuthService
{
    Task<OtpIssued> SignUpAsync(UserRole role, string name, string email, string? phone, string password);
    Task<OtpIssued> LoginWithPasswordAsync(UserRole role, string email, string password);
    Task<OtpIssued> RequestCodeAsync(UserRole role, string identifier);
    Task<OtpIssued> ResendAsync(Guid challengeId);
    Task<AuthResult> VerifyAsync(Guid challengeId, string code);
}

public sealed class AuthService : IAuthService
{
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    private readonly IUserRepository _users;
    private readonly IOtpRepository _otps;
    private readonly IEmailSender _email;

    public AuthService(IUserRepository users, IOtpRepository otps, IEmailSender email) =>
        (_users, _otps, _email) = (users, otps, email);

    public async Task<OtpIssued> SignUpAsync(UserRole role, string name, string email, string? phone, string password)
    {
        name = (name ?? "").Trim();
        email = (email ?? "").Trim().ToLowerInvariant();
        phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        password ??= "";

        // Guests can only register as customers. Admin accounts are created by the system owner.
        if (role != UserRole.Customer) throw new AuthException("Admin accounts are created by the system owner.", 403);

        // Server-side validation: never trust the browser.
        if (name.Length < 2) throw new AuthException("Enter your full name.");
        if (!Regex.IsMatch(email, @"^[^\s@]+@[^\s@]+\.[^\s@]+$")) throw new AuthException("Enter a valid email address.");
        if (password.Length < 8 || !password.Any(char.IsDigit)) throw new AuthException("Use at least 8 characters, including a number.");
        if (await _users.EmailExistsAsync(email)) throw new AuthException("An account with this email already exists. Sign in instead.", 409);

        User user;
        try { user = await _users.CreateAsync(role, name, email, phone, PasswordHasher.Hash(password)); }
        catch (InvalidOperationException) { throw new AuthException("An account with these details already exists.", 409); }

        return await IssueAsync(user, user.MaskedEmail());   // new accounts also verify with a code
    }

    public async Task<OtpIssued> LoginWithPasswordAsync(UserRole role, string email, string password)
    {
        var user = await _users.FindByEmailAsync(email.Trim().ToLowerInvariant(), role);
        // Same message for "no user" and "wrong password" so attackers can't probe for accounts.
        if (user is null || !PasswordHasher.Verify(password, user.PasswordHash))
            throw new AuthException("Email or password is incorrect.", 401);
        return await IssueAsync(user, user.MaskedEmail());
    }

    public async Task<OtpIssued> RequestCodeAsync(UserRole role, string identifier)
    {
        var id = identifier.Trim().ToLowerInvariant();
        var user = await _users.FindByIdentifierAsync(id, role)
            ?? throw new AuthException("We couldn't find an account with those details.", 404);
        // The code is always emailed to the address on the account, even if the person typed a phone number.
        return await IssueAsync(user, user.MaskedEmail());
    }

    public async Task<OtpIssued> ResendAsync(Guid challengeId)
    {
        var old = await _otps.GetAsync(challengeId) ?? throw new AuthException("Session expired. Please sign in again.", 404);
        var user = await _users.FindByIdAsync(old.UserId) ?? throw new AuthException("Account not found.", 404);
        old.Consumed = true;
        await _otps.UpdateAsync(old);
        return await IssueAsync(user, user.MaskedEmail());
    }

    public async Task<AuthResult> VerifyAsync(Guid challengeId, string code)
    {
        var c = await _otps.GetAsync(challengeId) ?? throw new AuthException("Session expired. Please sign in again.", 404);
        if (!c.IsUsable) throw new AuthException("This code is no longer valid. Request a new one.", 410);

        c.Attempts++;
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Hash(code.Trim(), c.Id)), Encoding.UTF8.GetBytes(c.CodeHash)))
        {
            await _otps.UpdateAsync(c);
            var left = OtpChallenge.MaxAttempts - c.Attempts;
            throw new AuthException(left > 0 ? $"That code is incorrect. {left} attempts left." : "Too many attempts. Request a new code.", 401);
        }

        c.Consumed = true;
        await _otps.UpdateAsync(c);
        await _users.TouchLastLoginAsync(c.UserId);
        var user = (await _users.FindByIdAsync(c.UserId))!;
        return new AuthResult(user.Id, user.Email, user.FullName, user.Role.ToString(), user.WorkspaceName, user.HomeRoute);
    }

    private async Task<OtpIssued> IssueAsync(User user, string destination)
    {
        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        var id = Guid.NewGuid();
        var challenge = new OtpChallenge
        {
            Id = id,
            UserId = user.Id,
            CodeHash = Hash(code, id),
            ExpiresAtUtc = DateTime.UtcNow.Add(CodeLifetime)
        };
        await _otps.SaveAsync(challenge);

        // Email not configured yet: local fallback so the app still runs. Never ship this way.
        if (!_email.IsConfigured)
            return new OtpIssued(challenge.Id, destination, code);

        try
        {
            await _email.SendAsync(user.Email, user.FullName, "Your Solène verification code",
                BuildHtml(user.FullName, code), BuildText(user.FullName, code));
        }
        catch
        {
            throw new AuthException("We couldn't send the verification email. Please try again in a moment.", 502);
        }
        return new OtpIssued(challenge.Id, destination, null);   // the code only travels by email
    }

    private static string BuildText(string name, string code) =>
        $"Hi {name},\n\nYour Solène verification code is {code}.\nIt expires in {CodeLifetime.TotalMinutes:0} minutes.\n\nIf you didn't try to sign in, you can ignore this email.";

    private static string BuildHtml(string name, string code) =>
        "<div style=\"font-family:Arial,sans-serif;max-width:420px;margin:auto;padding:24px;color:#222222\">" +
        "<h2 style=\"margin:0 0 8px\">Verify your identity</h2>" +
        $"<p style=\"color:#717171\">Hi {System.Net.WebUtility.HtmlEncode(name)}, use this code to finish signing in to Solène Stays.</p>" +
        $"<p style=\"font-size:34px;letter-spacing:10px;font-weight:700;background:#FFF0F3;color:#FF385C;padding:16px;text-align:center;border-radius:12px\">{code}</p>" +
        $"<p style=\"color:#717171;font-size:13px\">It expires in {CodeLifetime.TotalMinutes:0} minutes. If you didn't try to sign in, you can ignore this email.</p></div>";

    private static string Hash(string code, Guid salt) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{code}")));
}
