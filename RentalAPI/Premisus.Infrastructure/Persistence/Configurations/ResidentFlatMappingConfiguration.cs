using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class ResidentFlatMappingConfiguration : IEntityTypeConfiguration<ResidentFlatMapping>
{
    public void Configure(EntityTypeBuilder<ResidentFlatMapping> entity)
    {
        entity.ToTable("ResidentFlatMapping");
        entity.HasKey(e => e.Id).HasName("PK_ResidentFlatMapping");
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.ResidentId).HasColumnName("ResidentID");
        entity.Property(e => e.SocietyWingFlatConfigId).HasColumnName("SocietyWingFlatConfigID");
        entity.Property(e => e.OwnershipType).HasMaxLength(50);

        entity.HasOne(d => d.Resident)
            .WithMany(p => p.FlatMappings)
            .HasForeignKey(d => d.ResidentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_ResidentFlatMapping_Resident");

        entity.HasOne(d => d.SocietyWingFlatConfig)
            .WithMany()
            .HasForeignKey(d => d.SocietyWingFlatConfigId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_ResidentFlatMapping_SocietyWingFlatConfig");
    }
}
