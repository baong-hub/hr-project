using System;
using System.Collections.Generic;
using HR.Domain.Enums;

namespace HR.Domain.Entities;

public class User : BaseEntity
{
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? FullName { get; set; }
    public string? Address { get; set; }
    // Mặc định User: enum AccountType.Admin = 0 nên nếu không gán, tài khoản mới sẽ thành Admin
    public AccountType AccountType { get; set; } = AccountType.User;
    public string? AvatarUrl { get; set; }
    public int SiteId { get; set; }
    public bool IsActive { get; set; } = true;
    public int RoleId { get; set; }
    public UserStatus Status { get; set; } = UserStatus.ACTIVE;

    // Authentication & Verification
    public bool IsEmailVerified { get; set; } = false;
    public string? EmailVerificationToken { get; set; }
    public DateTime? EmailVerificationTokenExpiresAt { get; set; }
    public string? PasswordResetToken { get; set; }
    public DateTime? PasswordResetTokenExpiresAt { get; set; }
    public string? GoogleId { get; set; }

    // Navigation
    public Role Role { get; set; } = null!;
    public Site Site { get; set; } = null!;
    public Candidate? Candidate { get; set; }
    public Employer? Employer { get; set; }
    public ICollection<UserRole> UserRoles { get; set; } = [];
    public ICollection<UserSite> UserSites { get; set; } = [];
    public ICollection<RefreshToken> RefreshTokens { get; set; } = [];
}
