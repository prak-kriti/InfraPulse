using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace InfraPulse.Application.Services;

public sealed class AuthService(
    UserManager<ApplicationUser> userManager,
    IAppDbContext db,
    ITokenService tokens,
    IAuditLog audit,
    INotificationSender notifier,
    TimeProvider clock)
{
    private const string InvalidCredentials = "Invalid email or password.";

    public async Task<AuthResult> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        new Validator()
            .Required("fullName", request.FullName, 100, 2)
            .Email("email", request.Email)
            .Required("password", request.Password, 128)
            .Optional("phoneNumber", request.PhoneNumber, 20)
            .ThrowIfInvalid();

        var email = request.Email.Trim();
        if (await userManager.FindByEmailAsync(email) is not null)
            throw ValidationException.For("email", "An account with this email already exists.");

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = request.FullName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
            CreatedAt = clock.GetUtcNow(),
        };

        var result = await userManager.CreateAsync(user, request.Password);
        ThrowIfFailed(result, "password");
        ThrowIfFailed(await userManager.AddToRoleAsync(user, Roles.Citizen), "role");

        await audit.WriteAsync(AuditEvents.Registered, user.Id, Roles.Citizen, "User", user.Id.ToString(), ct: ct);
        return await IssueAsync(user, Roles.Citizen, Guid.CreateVersion7(), ct);
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var (user, role) = await AuthenticateAsync(request, ct);
        return await IssueAsync(user, role, Guid.CreateVersion7(), ct);
    }

    /// <summary>
    /// Verifies credentials with lockout and auditing, without issuing tokens. Used directly by the
    /// cookie-based Operations Portal and by <see cref="LoginAsync"/>.
    /// </summary>
    public async Task<(ApplicationUser User, string Role)> AuthenticateAsync(LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            throw new UnauthorizedException(InvalidCredentials, "invalid_credentials");

        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
        {
            await audit.WriteAsync(AuditEvents.LoginFailed, user?.Id, null, "User", user?.Id.ToString(),
                new { reason = user is null ? "unknown_account" : "inactive" }, ct);
            throw new UnauthorizedException(InvalidCredentials, "invalid_credentials");
        }

        if (await userManager.IsLockedOutAsync(user))
            throw new UnauthorizedException("Too many failed attempts. The account is temporarily locked; try again later.", "locked_out");

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);
            var locked = await userManager.IsLockedOutAsync(user);
            await audit.WriteAsync(locked ? AuditEvents.LockedOut : AuditEvents.LoginFailed, user.Id, null, "User",
                user.Id.ToString(), new { reason = "bad_password" }, ct);
            throw new UnauthorizedException(InvalidCredentials, "invalid_credentials");
        }

        await userManager.ResetAccessFailedCountAsync(user);
        var role = await GetSingleRoleAsync(user);
        await audit.WriteAsync(AuditEvents.LoginSucceeded, user.Id, role, "User", user.Id.ToString(), ct: ct);
        return (user, role);
    }

    public async Task<AuthResult> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new UnauthorizedException("Session expired. Please sign in again.", "invalid_refresh_token");

        var now = clock.GetUtcNow();
        var hash = tokens.Hash(refreshToken);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct)
            ?? throw new UnauthorizedException("Session expired. Please sign in again.", "invalid_refresh_token");

        if (token.RevokedAt is not null)
        {
            if (token.ReplacedByHash is not null)
            {
                // A rotated token was presented again: likely theft. Revoke the entire token family.
                await RevokeFamilyAsync(token.FamilyId, "reuse_detected", ct);
                await audit.WriteAsync(AuditEvents.RefreshReuseDetected, token.UserId, null, "User", token.UserId.ToString(), ct: ct);
            }
            throw new UnauthorizedException("Session expired. Please sign in again.", "invalid_refresh_token");
        }

        if (token.ExpiresAt <= now)
            throw new UnauthorizedException("Session expired. Please sign in again.", "invalid_refresh_token");

        var user = await userManager.FindByIdAsync(token.UserId.ToString());
        if (user is null || !user.IsActive)
        {
            await RevokeFamilyAsync(token.FamilyId, "user_inactive", ct);
            throw new UnauthorizedException("Session expired. Please sign in again.", "invalid_refresh_token");
        }

        var role = await GetSingleRoleAsync(user);
        var result = await IssueAsync(user, role, token.FamilyId, ct, rotateFrom: token);
        return result;
    }

    public async Task LogoutAsync(Guid? userId, string? refreshToken, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken)) await RevokeAsync(refreshToken, "logout", ct);
        if (userId is { } id) await audit.WriteAsync(AuditEvents.Logout, id, null, "User", id.ToString(), ct: ct);
    }

    public async Task<AuthResult> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken ct)
    {
        new Validator()
            .Required("currentPassword", request.CurrentPassword, 128)
            .Required("newPassword", request.NewPassword, 128)
            .Must(request.CurrentPassword != request.NewPassword, "newPassword", "The new password must differ from the current password.")
            .ThrowIfInvalid();

        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthorizedException();
        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded && result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.PasswordMismatch)))
            throw ValidationException.For("currentPassword", "The current password is incorrect.");
        ThrowIfFailed(result, "newPassword");

        user.MustChangePassword = false;
        ThrowIfFailed(await userManager.UpdateAsync(user), "user");
        await RevokeAllForUserAsync(user.Id, "password_changed", ct);

        var role = await GetSingleRoleAsync(user);
        await audit.WriteAsync(AuditEvents.PasswordChanged, user.Id, role, "User", user.Id.ToString(), ct: ct);
        return await IssueAsync(user, role, Guid.CreateVersion7(), ct);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct)
    {
        // Always behave identically to avoid account enumeration.
        if (string.IsNullOrWhiteSpace(request.Email)) return;
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive) return;

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        await notifier.SendPasswordResetAsync(user.Email!, token, ct);
        await audit.WriteAsync(AuditEvents.PasswordResetRequested, user.Id, null, "User", user.Id.ToString(), ct: ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        new Validator()
            .Email("email", request.Email)
            .Required("token", request.Token, 2048)
            .Required("newPassword", request.NewPassword, 128)
            .ThrowIfInvalid();

        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
            throw ValidationException.For("token", "The reset link is invalid or has expired.");

        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded && result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            throw ValidationException.For("token", "The reset link is invalid or has expired.");
        ThrowIfFailed(result, "newPassword");

        user.MustChangePassword = false;
        await userManager.UpdateAsync(user);
        await userManager.ResetAccessFailedCountAsync(user);
        await RevokeAllForUserAsync(user.Id, "password_reset", ct);
        await audit.WriteAsync(AuditEvents.PasswordReset, user.Id, null, "User", user.Id.ToString(), ct: ct);
    }

    public async Task<UserProfileDto> GetProfileAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Include(u => u.Department).SingleOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException();
        var role = await GetSingleRoleAsync(user);
        return ToProfile(user, role);
    }

    // ---------------------------------------------------------------- own profile (every role)

    private static readonly System.Text.RegularExpressions.Regex PhonePattern = new(@"^\+?[0-9][0-9 ()-]{6,19}$");

    public async Task<ProfileDto> GetMyProfileAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Include(u => u.Department).SingleOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException();
        var role = await GetSingleRoleAsync(user);
        // The sign-in before the current one, so users can spot access they do not recognise.
        var signIns = await db.AuditEvents.Where(e => e.ActorId == userId && e.EventType == AuditEvents.LoginSucceeded)
            .OrderByDescending(e => e.Id).Select(e => e.OccurredAt).Take(2).ToListAsync(ct);
        return new ProfileDto(user.Id, user.FullName, user.Email!, role, user.Department?.Name, user.PhoneNumber,
            user.CreatedAt, signIns.Count > 1 ? signIns[1] : null);
    }

    /// <summary>Users can change their display name and phone. Email, role and department are managed by administrators.</summary>
    public async Task<ProfileDto> UpdateMyProfileAsync(Guid userId, UpdateProfileRequest r, CancellationToken ct)
    {
        var phone = string.IsNullOrWhiteSpace(r.PhoneNumber) ? null : r.PhoneNumber.Trim();
        new Validator()
            .Required("fullName", r.FullName, 100, 2)
            .Must(phone is null || PhonePattern.IsMatch(phone), "phoneNumber", "Enter a valid phone number, e.g. +91 98765 43210.")
            .ThrowIfInvalid();
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthorizedException();
        user.FullName = r.FullName.Trim();
        user.PhoneNumber = phone;
        ThrowIfFailed(await userManager.UpdateAsync(user), "fullName");
        await audit.WriteAsync(AuditEvents.ProfileUpdated, user.Id, null, "User", user.Id.ToString(), ct: ct);
        return await GetMyProfileAsync(userId, ct);
    }

    // ---------------------------------------------------------------- portal single sign-on

    /// <summary>How long a portal ticket stays valid. It is redeemed immediately by a browser form post.</summary>
    public static readonly TimeSpan PortalTicketLifetime = TimeSpan.FromSeconds(60);

    /// <summary>Issues a single-use ticket for active municipal staff (officer, field worker, administrator) with no pending password change.</summary>
    public async Task<PortalTicketDto> CreatePortalTicketAsync(Guid userId, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive) throw new UnauthorizedException();
        var role = await GetSingleRoleAsync(user);
        if (role is not (Roles.Officer or Roles.FieldWorker or Roles.Administrator))
            throw new ForbiddenException("The Operations Portal is available to municipal staff only.");
        if (user.MustChangePassword) throw new ForbiddenException("Change your temporary password first.");

        var now = clock.GetUtcNow();
        await db.PortalTickets.Where(t => t.ExpiresAt < now.AddHours(-1)).ExecuteDeleteAsync(ct); // housekeeping
        var raw = tokens.CreateRefreshTokenValue();
        var ticket = new PortalTicket
        {
            Id = Guid.CreateVersion7(), UserId = user.Id, TokenHash = tokens.Hash(raw),
            CreatedAt = now, ExpiresAt = now.Add(PortalTicketLifetime),
        };
        db.PortalTickets.Add(ticket);
        await db.SaveChangesAsync(ct);
        return new PortalTicketDto(raw, ticket.ExpiresAt);
    }

    /// <summary>
    /// Redeems a portal ticket exactly once (atomic conditional update) and re-checks the account, so a ticket
    /// cannot outlive a deactivation, role change or pending password change.
    /// </summary>
    public async Task<(ApplicationUser User, string Role)> RedeemPortalTicketAsync(string? ticket, CancellationToken ct)
    {
        const string Invalid = "This sign-in link has expired. Open the Operations Portal again from the web app.";
        if (string.IsNullOrWhiteSpace(ticket) || ticket.Length > 200) throw new UnauthorizedException(Invalid, "invalid_ticket");
        var hash = tokens.Hash(ticket);
        var now = clock.GetUtcNow();
        var claimed = await db.PortalTickets
            .Where(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
        if (claimed != 1) throw new UnauthorizedException(Invalid, "invalid_ticket");

        var userId = await db.PortalTickets.Where(t => t.TokenHash == hash).Select(t => t.UserId).SingleAsync(ct);
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || user.MustChangePassword) throw new UnauthorizedException(Invalid, "invalid_ticket");
        var role = await GetSingleRoleAsync(user);
        if (role is not (Roles.Officer or Roles.FieldWorker or Roles.Administrator)) throw new UnauthorizedException(Invalid, "invalid_ticket");

        await audit.WriteAsync(AuditEvents.PortalSso, user.Id, role, "User", user.Id.ToString(), ct: ct);
        return (user, role);
    }

    // ---------------------------------------------------------------- helpers

    public async Task RevokeAllForUserAsync(Guid userId, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokedReason, reason), ct);
    }

    private async Task RevokeFamilyAsync(Guid familyId, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokedReason, reason), ct);
    }

    private async Task RevokeAsync(string refreshToken, string reason, CancellationToken ct)
    {
        var hash = tokens.Hash(refreshToken);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null) return;
        await RevokeFamilyAsync(token.FamilyId, reason, ct);
    }

    private async Task<AuthResult> IssueAsync(ApplicationUser user, string role, Guid familyId, CancellationToken ct, RefreshToken? rotateFrom = null)
    {
        var now = clock.GetUtcNow();
        var raw = tokens.CreateRefreshTokenValue();
        var hash = tokens.Hash(raw);
        var expires = now.Add(tokens.RefreshTokenLifetime);

        if (rotateFrom is not null)
        {
            rotateFrom.RevokedAt = now;
            rotateFrom.RevokedReason = "rotated";
            rotateFrom.ReplacedByHash = hash;
        }

        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            TokenHash = hash,
            FamilyId = familyId,
            CreatedAt = now,
            ExpiresAt = expires,
        });
        await db.SaveChangesAsync(ct);

        var departmentName = user.Department?.Name;
        if (departmentName is null && user.DepartmentId is { } deptId)
            departmentName = await db.Departments.Where(d => d.Id == deptId).Select(d => d.Name).SingleOrDefaultAsync(ct);

        var access = tokens.CreateAccessToken(user, role);
        return new AuthResult(new AuthResponse(access.Token, access.ExpiresAt, ToProfile(user, role, departmentName)), raw, expires);
    }

    private async Task<string> GetSingleRoleAsync(ApplicationUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        return roles.Count == 1 ? roles[0] : throw new UnauthorizedException("Account is not configured correctly.");
    }

    private static UserProfileDto ToProfile(ApplicationUser user, string role, string? departmentName = null) =>
        new(user.Id, user.FullName, user.Email!, role, user.DepartmentId, departmentName ?? user.Department?.Name, user.MustChangePassword);

    internal static void ThrowIfFailed(IdentityResult result, string field)
    {
        if (result.Succeeded) return;
        throw new ValidationException(new Dictionary<string, string[]>
        {
            [field] = result.Errors.Select(e => e.Description).ToArray(),
        });
    }
}
