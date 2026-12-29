using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class PmAdminAccountConfiguration : IEntityTypeConfiguration<PmAdminAccount>
{
    private readonly string _dateTimeColumnType;

    public PmAdminAccountConfiguration(string dateTimeColumnType = "timestamp without time zone")
    {
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<PmAdminAccount> entity)
    {
        entity.ToTable("PmAdminAccounts");

        entity.HasKey(x => x.ID);

        entity.Property(x => x.Name)
            .HasMaxLength(150)
            .IsRequired();

        entity.Property(x => x.Email)
            .HasMaxLength(255)
            .IsRequired();

        entity.Property(x => x.Phone)
            .HasMaxLength(20);

        entity.Property(x => x.Username)
            .HasMaxLength(100)
            .IsRequired();

        entity.Property(x => x.IsActive)
            .HasDefaultValue(true);

        entity.Property(x => x.CreatedDate)
            .HasColumnType(_dateTimeColumnType)
            .HasDefaultValueSql("CURRENT_TIMESTAMP");

        entity.Property(x => x.ModifiedDate)
            .HasColumnType(_dateTimeColumnType);

        entity.HasOne<PmAccount>()
            .WithMany()
            .HasForeignKey(x => x.SocietyID)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_PmAdminAccounts_PmAccount");
    }
}
