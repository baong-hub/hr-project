using HR.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HR.Infrastructure.Persistence.Configurations;

public class PaymentTransactionConfiguration : IEntityTypeConfiguration<PaymentTransaction>
{
    public void Configure(EntityTypeBuilder<PaymentTransaction> builder)
    {
        builder.ToTable("payment_transactions");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("datetime(6)").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("datetime(6)");
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at").HasColumnType("datetime(6)");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.DeletedBy).HasColumnName("deleted_by");

        builder.Property(x => x.OrderId).HasColumnName("order_id").HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.OrderId).IsUnique();

        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.HasIndex(x => x.CompanyId);

        builder.Property(x => x.Plan).HasColumnName("plan").HasMaxLength(50).HasConversion<string>().IsRequired();
        builder.Property(x => x.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(x => x.Months).HasColumnName("months").IsRequired();
        builder.Property(x => x.PaidAt).HasColumnName("paid_at").HasColumnType("datetime(6)").IsRequired();

        builder.HasOne(x => x.Company)
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
