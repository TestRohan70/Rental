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
            .HasMaxLength(100)
            .IsRequired();

        entity.Property(e => e.Name)
            .HasMaxLength(100)
            .IsRequired();

        entity.Property(e => e.IsActive)
            .HasDefaultValue(true);

        entity.Property(e => e.SocietyID)
            .HasColumnName("SocietyID")
            .IsRequired();

        entity.HasOne<PmAccount>()
            .WithMany()
            .HasForeignKey(e => e.SocietyID)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_wings_PmAccount");
    }
}
