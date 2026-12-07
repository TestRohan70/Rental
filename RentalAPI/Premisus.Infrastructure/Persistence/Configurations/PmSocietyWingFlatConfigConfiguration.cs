using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class PmSocietyWingFlatConfigConfiguration : IEntityTypeConfiguration<PmSocietyWingFlatConfig>
{
    public void Configure(EntityTypeBuilder<PmSocietyWingFlatConfig> entity)
    {
        entity.ToTable("pmSocietyWingFlatConfig");
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.SocietyId).HasColumnName("SocietyID");
        entity.Property(e => e.WingId).HasColumnName("WingID");
        entity.Property(e => e.FloorId).HasColumnName("FloorID");
        entity.Property(e => e.FlatTypeId).HasColumnName("FlatTypeID");
        entity.Property(e => e.FlatID).HasColumnName("FlatID");
        entity.Property(e => e.FlatNumber).HasColumnName("FlatNumber").HasMaxLength(50);

        entity.HasIndex(e => new { e.SocietyId, e.WingId, e.FloorId, e.FlatTypeId })
            .HasDatabaseName("IX_SocietyWingFlatConfig_FlatType");

        entity.HasOne(d => d.Society)
            .WithMany()
            .HasForeignKey(d => d.SocietyId)
            .HasConstraintName("FK_SocietyWingFlatConfig_Society");

        entity.HasOne(d => d.Wing)
            .WithMany()
            .HasForeignKey(d => d.WingId)
            .HasConstraintName("FK_SocietyWingFlatConfig_Wing");

        entity.HasOne(d => d.Floor)
            .WithMany()
            .HasForeignKey(d => d.FloorId)
            .HasConstraintName("FK_SocietyWingFlatConfig_Floor");

        entity.HasOne(d => d.FlatType)
            .WithMany()
            .HasForeignKey(d => d.FlatTypeId)
            .HasConstraintName("FK_SocietyWingFlatConfig_FlatType");

        entity.HasOne(d => d.Flat)
            .WithMany()
            .HasForeignKey(d => d.FlatID)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_pmSocietyWingFlatConfig_pmFlatConfig");
    }
}
