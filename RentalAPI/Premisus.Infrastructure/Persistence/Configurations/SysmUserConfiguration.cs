using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class SysmUserConfiguration : IEntityTypeConfiguration<SysmUser>
{
    private readonly string _dateTimeColumnType;

    public SysmUserConfiguration(string dateTimeColumnType = "timestamp without time zone")
    {
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<SysmUser> entity)
    {
        entity.ToTable("SysmUser");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.Email).HasMaxLength(200);
        entity.Property(e => e.Password).HasMaxLength(400);
        entity.Property(e => e.UserName).HasMaxLength(200);
        entity.Property(e => e.Role).HasMaxLength(50);
        entity.Property(e => e.IsActive).HasDefaultValue(true);
        entity.Property(e => e.CreatedDate).HasColumnType(_dateTimeColumnType).HasDefaultValueSql("CURRENT_TIMESTAMP");
        entity.Property(e => e.UpdatedDate).HasColumnType(_dateTimeColumnType);

        entity.HasIndex(e => e.AdminID, "UX_SysmUser_AdminID")
            .IsUnique()
            .HasFilter("\"AdminID\" IS NOT NULL");

        entity.HasOne(d => d.RoleNavigation)
            .WithMany(p => p.Users)
            .HasForeignKey(d => d.RoleId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SysmUser_Role");

        entity.HasOne<PmAdminAccount>()
            .WithMany()
            .HasForeignKey(e => e.AdminID)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SysmUser_PmAdminAccounts");
    }
}
