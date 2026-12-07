using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class SocietyMasterConfiguration : IEntityTypeConfiguration<SocietyMaster>
{
    public void Configure(EntityTypeBuilder<SocietyMaster> entity)
    {
        entity.ToTable("society");
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.Code).HasMaxLength(100);
        entity.Property(e => e.Name).HasMaxLength(100);
        entity.Property(e => e.Location).HasMaxLength(100);
    }
}
