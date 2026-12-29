using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class PmFlatConfigConfiguration : IEntityTypeConfiguration<PmFlatConfig>
{
    private readonly string _dateTimeColumnType;

    public PmFlatConfigConfiguration(string dateTimeColumnType = "timestamp without time zone")
    {
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<PmFlatConfig> entity)
    {
        entity.ToTable("pmFlatConfig");

        entity.HasKey(e => e.Id);

        entity.Property(e => e.Id)
            .HasColumnName("ID");

        entity.Property(e => e.FlatNumber)
            .HasMaxLength(50)
            .IsRequired();

        entity.Property(e => e.FlatTypeID)
            .HasColumnName("FlatTypeID")
            .IsRequired();

        entity.Property(e => e.IsActive)
            .HasDefaultValue(true);

        entity.Property(e => e.CreatedDate)
            .HasColumnType(_dateTimeColumnType)
            .HasDefaultValueSql("CURRENT_TIMESTAMP");

        entity.Property(e => e.ModifiedDate)
            .HasColumnType(_dateTimeColumnType);

        entity.HasOne(e => e.FlatType)
            .WithMany()
            .HasForeignKey(e => e.FlatTypeID)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_pmFlatConfig_FlatCategory");
    }
}
