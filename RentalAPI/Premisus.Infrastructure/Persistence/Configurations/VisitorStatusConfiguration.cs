using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class VisitorStatusConfiguration : IEntityTypeConfiguration<VisitorStatus>
{
    public void Configure(EntityTypeBuilder<VisitorStatus> entity)
    {
        entity.ToTable("VisitorStatus");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Code).HasMaxLength(50);
        entity.Property(e => e.Name).HasMaxLength(100);
        entity.Property(e => e.Description).HasMaxLength(500);
    }
}
