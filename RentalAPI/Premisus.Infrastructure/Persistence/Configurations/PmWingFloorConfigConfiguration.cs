using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class PmWingFloorConfigConfiguration : IEntityTypeConfiguration<PmWingFloorConfig>
{
    public void Configure(EntityTypeBuilder<PmWingFloorConfig> entity)
    {
        entity.ToTable("pmWingFloorConfig");
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.WingId).HasColumnName("WingID");
        entity.Property(e => e.FloorId).HasColumnName("FloorID");

        entity.HasIndex(e => new { e.WingId, e.FloorId })
            .IsUnique()
            .HasDatabaseName("UQ_WingFloorConfig");

        entity.HasOne(d => d.Wing)
            .WithMany()
            .HasForeignKey(d => d.WingId)
            .HasConstraintName("FK_WingFloorConfig_Wing");

        entity.HasOne(d => d.Floor)
            .WithMany()
            .HasForeignKey(d => d.FloorId)
            .HasConstraintName("FK_WingFloorConfig_Floor");
    }
}
