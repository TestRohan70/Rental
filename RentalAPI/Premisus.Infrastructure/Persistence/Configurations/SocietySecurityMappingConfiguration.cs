using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class SocietySecurityMappingConfiguration : IEntityTypeConfiguration<SocietySecurityMapping>
{
    private readonly string _dateTimeColumnType;

    public SocietySecurityMappingConfiguration(string dateTimeColumnType = "timestamp without time zone")
    {
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<SocietySecurityMapping> entity)
    {
        entity.ToTable("SocietySecurityMapping");

        entity.HasKey(e => e.ID);

        entity.Property(e => e.IsActive).HasDefaultValue(true);
        entity.Property(e => e.CreatedDate).HasColumnType(_dateTimeColumnType).HasDefaultValueSql("CURRENT_TIMESTAMP");

        entity.HasIndex(e => new { e.SocietyID, e.UserID }, "UQ_SocietySecurityMapping_SocietyID_UserID")
            .IsUnique();

        entity.HasOne(e => e.Society)
            .WithMany()
            .HasForeignKey(e => e.SocietyID)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SocietySecurityMapping_PmAccounts_SocietyID");

        entity.HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserID)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SocietySecurityMapping_SysmUsers_UserID");
    }
}
