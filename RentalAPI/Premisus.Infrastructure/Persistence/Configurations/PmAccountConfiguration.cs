using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class PmAccountConfiguration : IEntityTypeConfiguration<PmAccount>
{
    private readonly bool _isNpgsql;

    public PmAccountConfiguration(bool isNpgsql)
    {
        _isNpgsql = isNpgsql;
    }

    public void Configure(EntityTypeBuilder<PmAccount> entity)
    {
        entity.ToTable("PmAccount");

        entity.HasKey(x => x.ID);
        entity.Property(x => x.ID).ValueGeneratedOnAdd();

        if (!_isNpgsql)
        {
            entity.Property(x => x.SpcDtl).HasConversion(
                v => v == null ? null : v.RootElement.GetRawText(),
                v => string.IsNullOrWhiteSpace(v) ? null : JsonDocument.Parse(v, default));
        }
    }
}
