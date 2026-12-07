using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class SocietySecurityMappingConfiguration : IEntityTypeConfiguration<SocietySecurityMapping>
{
    public void Configure(EntityTypeBuilder<SocietySecurityMapping> entity)
    {
        entity.ToTable("SocietySecurityMapping");

        entity.HasKey(e => e.ID);

        entity.HasIndex(e => new { e.SocietyID, e.UserID })
            .IsUnique();

        entity.HasOne(e => e.Society)
            .WithMany()
            .HasForeignKey(e => e.SocietyID)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SocietySecurityMapping_PmAccounts_SocietyID");

        entity.HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserID)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
