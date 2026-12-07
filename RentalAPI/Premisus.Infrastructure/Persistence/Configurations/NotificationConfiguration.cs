using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    private readonly string _dateTimeColumnType;

    public NotificationConfiguration(string dateTimeColumnType)
    {
        _dateTimeColumnType = dateTimeColumnType;
    }

    public void Configure(EntityTypeBuilder<Notification> entity)
    {
        entity.ToTable("Notifications");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.CreatedDate).HasColumnType(_dateTimeColumnType);
        entity.Property(e => e.Title).HasMaxLength(200);

        entity.HasOne(d => d.Resident)
            .WithMany(p => p.Notifications)
            .HasForeignKey(d => d.ResidentId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(d => d.User)
            .WithMany(p => p.Notifications)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
