using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class FloorMasterConfiguration : IEntityTypeConfiguration<FloorMaster>
{
    public void Configure(EntityTypeBuilder<FloorMaster> entity)
    {
        entity.ToTable("floors");
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.Code).HasMaxLength(100);
        entity.Property(e => e.Name).HasMaxLength(100);
    }
}
