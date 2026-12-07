using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class WingMasterConfiguration : IEntityTypeConfiguration<WingMaster>
{
    public void Configure(EntityTypeBuilder<WingMaster> entity)
    {
        entity.ToTable("wings");

        entity.HasKey(e => e.Id);

        entity.Property(e => e.Id)
            .HasColumnName("ID");

        entity.Property(e => e.Code)
            .HasMaxLength(100);

        entity.Property(e => e.Name)
            .HasMaxLength(100);

        entity.Property(e => e.SocietyID)
            .HasColumnName("SocietyID")
            .IsRequired();
    }
}
