using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class PmAccountConfiguration : IEntityTypeConfiguration<PmAccount>
{
    private readonly bool _isNpgsql;
    private readonly string _dateTimeColumnType;

    public PmAccountConfiguration(bool isNpgsql, string dateTimeColumnType = "timestamp without time zone")
    {
        _isNpgsql = isNpgsql;
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<PmAccount> entity)
    {
        entity.ToTable("PmAccount");

        entity.HasKey(x => x.ID);
        entity.Property(x => x.ID).ValueGeneratedOnAdd();
        entity.Property(x => x.SocName).HasMaxLength(200).IsRequired();
        entity.Property(x => x.Code).HasMaxLength(50).IsRequired();
        entity.Property(x => x.Email).HasMaxLength(150);
        entity.Property(x => x.Phone).HasMaxLength(20);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedDate).HasColumnType(_dateTimeColumnType).HasDefaultValueSql("CURRENT_TIMESTAMP");
        entity.Property(x => x.ModifiedDate).HasColumnType(_dateTimeColumnType);

        entity.HasIndex(x => x.Code, "UX_Account_Code").IsUnique();

        if (!_isNpgsql)
        {
            entity.Property(x => x.SpcDtl).HasConversion(
                v => v == null ? null : v.RootElement.GetRawText(),
                v => string.IsNullOrWhiteSpace(v) ? null : JsonDocument.Parse(v, default));
        }
    }
}
