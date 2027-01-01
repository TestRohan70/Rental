using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence.Configurations;

namespace Premisus.Infrastructure.Persistence;

public partial class AppDbContext : DbContext
{
    public AppDbContext()
    {
    }

    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Role> Roles { get; set; }

    public virtual DbSet<SysmUser> SysmUsers { get; set; }

    public virtual DbSet<Resident> Residents { get; set; }

    public virtual DbSet<SocietyUserMapping> SocietyUserMappings { get; set; }

    public virtual DbSet<ResidentFlatMapping> ResidentFlatMappings { get; set; }

    public virtual DbSet<Notification> Notifications { get; set; }

    public virtual DbSet<VisitorRequest> VisitorRequests { get; set; }

    public virtual DbSet<VisitorStatus> VisitorStatuses { get; set; }

    public virtual DbSet<VisitorVisit> VisitorVisits { get; set; }

    public virtual DbSet<WingMaster> WingMasters { get; set; }

    public virtual DbSet<FloorMaster> FloorMasters { get; set; }

    public virtual DbSet<FlatMaster> FlatMasters { get; set; }

    public virtual DbSet<FlatCategoryMaster> FlatCategoryMasters { get; set; }

    public virtual DbSet<PmWingFloorConfig> PmWingFloorConfigs { get; set; }

    public virtual DbSet<PmSocietyWingFlatConfig> PmSocietyWingFlatConfigs { get; set; }
    public virtual DbSet<PmAccount> PmAccounts { get; set; }
    public virtual DbSet<PmAdminAccount> PmAdminAccounts { get; set; }
    public virtual DbSet<PmFlatConfig> PmFlatConfigs { get; set; }
    public DbSet<SocietySecurityMapping> SocietySecurityMappings { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            throw new InvalidOperationException(
                "AppDbContext is not configured. Supply DbContextOptions through dependency injection or explicit options builder.");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var isNpgsql = Database.IsNpgsql();
        var dateTimeColumnType = isNpgsql
            ? "timestamp without time zone"
            : "datetime";

        modelBuilder.ApplyConfiguration(new RoleConfiguration());
        modelBuilder.ApplyConfiguration(new PmFlatConfigConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new SocietySecurityMappingConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new SysmUserConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new ResidentConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new SocietyUserMappingConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new ResidentFlatMappingConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new NotificationConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new PmAdminAccountConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new VisitorRequestConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new VisitorStatusConfiguration());
        modelBuilder.ApplyConfiguration(new VisitorVisitConfiguration(dateTimeColumnType));
        modelBuilder.ApplyConfiguration(new SocietyMasterConfiguration());
        modelBuilder.ApplyConfiguration(new WingMasterConfiguration());
        modelBuilder.ApplyConfiguration(new FloorMasterConfiguration());
        modelBuilder.ApplyConfiguration(new FlatMasterConfiguration());
        modelBuilder.ApplyConfiguration(new FlatCategoryMasterConfiguration());
        modelBuilder.ApplyConfiguration(new PmWingFloorConfigConfiguration());
        modelBuilder.ApplyConfiguration(new PmSocietyWingFlatConfigConfiguration());
        modelBuilder.ApplyConfiguration(new PmAccountConfiguration(isNpgsql, dateTimeColumnType));

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
