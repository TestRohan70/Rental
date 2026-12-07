using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class FlatMasterConfiguration : IEntityTypeConfiguration<FlatMaster>
{
    public void Configure(EntityTypeBuilder<FlatMaster> entity)
    {
        entity.ToTable("Flat");
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.Code).HasColumnName("CODE").HasMaxLength(20);
        entity.Property(e => e.TypeId).HasColumnName("TypeID");
        entity.HasOne(d => d.Type)
            .WithMany()
            .HasForeignKey(d => d.TypeId)
            .HasConstraintName("FK_FLAT_FLACategory_TypeID");
    }
}
