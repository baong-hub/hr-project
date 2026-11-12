using HR.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HR.Infrastructure.Persistence.Configurations;

public class CandidateContactUnlockConfiguration : IEntityTypeConfiguration<CandidateContactUnlock>
{
    public void Configure(EntityTypeBuilder<CandidateContactUnlock> builder)
    {
        builder.ToTable("candidate_contact_unlocks");
        builder.HasKey(x => x.Id);

        // Mỗi công ty chỉ trả 1 lượt cho mỗi ứng viên; đếm lượt theo tháng dùng (company_id, unlocked_at)
        builder.HasIndex(x => new { x.CompanyId, x.CandidateId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.UnlockedAt });

        builder.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Candidate).WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
    }
}
