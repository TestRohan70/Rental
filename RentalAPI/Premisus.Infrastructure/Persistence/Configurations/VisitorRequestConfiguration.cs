using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class VisitorRequestConfiguration : IEntityTypeConfiguration<VisitorRequest>
{
    private readonly string _dateTimeColumnType;

    public VisitorRequestConfiguration(string dateTimeColumnType)
    {
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<VisitorRequest> entity)
    {
        entity.ToTable("VisitorRequest");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.VisitorName).HasMaxLength(200).IsRequired();
        entity.Property(e => e.VisitorPhone).HasMaxLength(20);
        entity.Property(e => e.Purpose).HasMaxLength(500);
        entity.Property(e => e.Wing).HasMaxLength(100);
        entity.Property(e => e.CreatedDate).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.RespondedDate).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.AcknowledgedDate).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.VisitorPhotoUrl).HasMaxLength(500);
        entity.Property(e => e.VisitType).HasMaxLength(30);
        entity.Property(e => e.ExpectedArrivalDateTime).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.OTPHash).HasMaxLength(500);
        entity.Property(e => e.OTPExpiresAt).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.OTPVerifiedAt).HasColumnType(_dateTimeColumnType);

        entity.HasOne(d => d.Resident)
            .WithMany()
            .HasForeignKey(d => d.ResidentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorRequest_Resident");

        entity.HasOne(d => d.SecurityUser)
            .WithMany()
            .HasForeignKey(d => d.SecurityUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorRequest_Security");

        entity.HasOne(d => d.Society)
            .WithMany()
            .HasForeignKey(d => d.SocietyId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorRequest_Society");

        entity.HasOne(d => d.SocietyWingFlatConfig)
            .WithMany()
            .HasForeignKey(d => d.SocietyWingFlatConfigId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorRequest_SocietyWingFlatConfig");

        entity.HasOne(d => d.Status)
            .WithMany()
            .HasForeignKey(d => d.StatusId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorRequest_Status");
    }
}
