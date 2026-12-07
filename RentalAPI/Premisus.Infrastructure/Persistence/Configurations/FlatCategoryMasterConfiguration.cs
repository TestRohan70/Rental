using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class FlatCategoryMasterConfiguration : IEntityTypeConfiguration<FlatCategoryMaster>
{
    public void Configure(EntityTypeBuilder<FlatCategoryMaster> entity)
    {
        entity.ToTable("FlatCategory");
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.Type).HasColumnName("Type").HasMaxLength(20);
    }
}
