using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Premisus.Domain.Entities;

namespace Premisus.Infrastructure.Persistence.Configurations;

public sealed class SysmUserConfiguration : IEntityTypeConfiguration<SysmUser>
{
    public void Configure(EntityTypeBuilder<SysmUser> entity)
    {
        entity.ToTable("SysmUser");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasColumnName("ID");
        entity.Property(e => e.Email).HasMaxLength(200);
        entity.Property(e => e.Password).HasMaxLength(400);
        entity.Property(e => e.UserName).HasMaxLength(200);
        entity.Property(e => e.Role).HasMaxLength(50);

        entity.HasOne(d => d.RoleNavigation)
            .WithMany(p => p.Users)
            .HasForeignKey(d => d.RoleId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_SysmUser_Role");
    }
}
