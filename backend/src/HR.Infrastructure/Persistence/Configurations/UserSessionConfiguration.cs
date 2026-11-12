using HR.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HR.Infrastructure.Persistence.Configurations;

public class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        // Mỗi request có token đều tra phiên theo SessionId (kiểm tra đã đăng xuất / bị thu hồi chưa)
        builder.Property(x => x.SessionId).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.SessionId).IsUnique();

        builder.Property(x => x.RefreshToken).HasMaxLength(64);
        builder.HasIndex(x => x.RefreshToken);

        builder.HasIndex(x => new { x.UserId, x.IsRevoked });

        builder.Property(x => x.DeviceName).HasMaxLength(255);
        builder.Property(x => x.Browser).HasMaxLength(512);
        builder.Property(x => x.IpAddress).HasMaxLength(64);
    }
}
