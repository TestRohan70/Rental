using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class VisitorVisitConfiguration : IEntityTypeConfiguration<VisitorVisit>
{
    private readonly string _dateTimeColumnType;

    public VisitorVisitConfiguration(string dateTimeColumnType)
    {
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<VisitorVisit> entity)
    {
        entity.ToTable("VisitorVisit");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.CheckInDateTime).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.CheckOutDateTime).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.Gate).HasMaxLength(100);
        entity.Property(e => e.CreatedDate).HasColumnType(_dateTimeColumnType);

        entity.HasOne(d => d.VisitorRequest)
            .WithMany(p => p.VisitorVisits)
            .HasForeignKey(d => d.VisitorRequestId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorVisit_VisitorRequest");

        entity.HasOne(d => d.CheckInSecurityUser)
            .WithMany()
            .HasForeignKey(d => d.CheckInSecurityUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorVisit_CheckInSecurity");

        entity.HasOne(d => d.CheckOutSecurityUser)
            .WithMany()
            .HasForeignKey(d => d.CheckOutSecurityUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorVisit_CheckOutSecurity");

        entity.HasOne(d => d.Status)
            .WithMany()
            .HasForeignKey(d => d.StatusId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_VisitorVisit_Status");
    }
}
