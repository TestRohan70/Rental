using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class SocietyUserMappingConfiguration : IEntityTypeConfiguration<SocietyUserMapping>
{
    public void Configure(EntityTypeBuilder<SocietyUserMapping> entity)
    {
        entity.ToTable("SocietyUserMapping");
        entity.HasKey(e => e.Id).HasName("PK_SocietyUserMapping");
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.SocietyId).HasColumnName("SocietyID");
        entity.Property(e => e.UserId).HasColumnName("UserID");

        entity.HasIndex(e => new { e.SocietyId, e.UserId }, "UQ_SocietyUserMapping_Society_User").IsUnique();

        entity.HasOne(d => d.Society)
            .WithMany()
            .HasForeignKey(d => d.SocietyId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SocietyUserMapping_Society");

        entity.HasOne(d => d.User)
            .WithMany(p => p.SocietyUserMappings)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SocietyUserMapping_User");
    }
}
