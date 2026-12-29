using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class ResidentConfiguration : IEntityTypeConfiguration<Resident>
{
    private readonly string _dateTimeColumnType;

    public ResidentConfiguration(string dateTimeColumnType)
    {
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<Resident> entity)
    {
        entity.ToTable("Resident");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("Id");
        entity.Property(e => e.Address).HasMaxLength(500);
        entity.Property(e => e.CreatedDate).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.Name).HasMaxLength(200).IsRequired();
        entity.Property(e => e.Status).HasMaxLength(20).HasDefaultValue("Pending");
        entity.Property(e => e.UpdatedDate).HasColumnType(_dateTimeColumnType);

        entity.HasOne(d => d.User)
            .WithOne(p => p.Resident)
            .HasForeignKey<Resident>(d => d.UserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_Resident_SysmUser");

        entity.HasOne(d => d.ApprovedByUser)
            .WithMany()
            .HasForeignKey(d => d.ApprovedBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
