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
        entity.Property(e => e.FlatTypeId).HasColumnName("FlatTypeID").IsRequired(false);
        entity.Property(e => e.FlatID).HasColumnName("FlatID");
        entity.Property(e => e.FlatNumber).HasColumnName("FlatNumber").HasMaxLength(50);
        entity.Property(e => e.IsActive).HasDefaultValue(true);

        entity.HasIndex(e => new { e.SocietyId, e.WingId, e.FloorId, e.FlatID }, "UQ_SocietyWingFlatConfig")
            .IsUnique();

        entity.HasOne(d => d.Society)
            .WithMany()
            .HasForeignKey(d => d.SocietyId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SocietyWingFlatConfig_Society");

        entity.HasOne(d => d.Wing)
            .WithMany()
            .HasForeignKey(d => d.WingId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_pmSocietyWingFlatConfig_Wing");

        entity.HasOne(d => d.Floor)
            .WithMany()
            .HasForeignKey(d => d.FloorId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_pmSocietyWingFlatConfig_Floor");

        entity.HasOne(d => d.FlatType)
            .WithMany()
            .HasForeignKey(d => d.FlatTypeId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SocietyWingFlatConfig_FlatType");

        entity.HasOne(d => d.Flat)
            .WithMany()
            .HasForeignKey(d => d.FlatID)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_pmSocietyWingFlatConfig_pmFlatConfig");
    }
}
