using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartSupport.Domain.Entities;

namespace SmartSupport.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> b)
    {
        b.ToTable("Organizations");
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.Slug).HasMaxLength(50).IsRequired();
        b.HasIndex(x => x.Slug).IsUnique();
        b.Property(x => x.Website).HasMaxLength(512);
        b.Property(x => x.LogoUrl).HasMaxLength(512);
        b.Property(x => x.Industry).HasMaxLength(100);
        b.Property(x => x.CompanySize).HasMaxLength(32);
        b.HasIndex(x => x.Status);
    }
}

internal sealed class OrganizationSettingsConfiguration : IEntityTypeConfiguration<OrganizationSettings>
{
    public void Configure(EntityTypeBuilder<OrganizationSettings> b)
    {
        b.ToTable("OrganizationSettings");
        b.HasOne<Organization>().WithOne(o => o.Settings)
            .HasForeignKey<OrganizationSettings>(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.OrganizationId).IsUnique();
        b.Property(x => x.TimeZone).HasMaxLength(64).IsRequired();
        b.Property(x => x.SupportEmail).HasMaxLength(256);
        b.Property(x => x.PrimaryColor).HasMaxLength(7).IsRequired();
        b.Property(x => x.TicketPrefix).HasMaxLength(6).IsRequired();
        b.Property(x => x.AiAssistantName).HasMaxLength(64).IsRequired();
        b.Property(x => x.AiGreeting).HasMaxLength(500);
    }
}

internal sealed class SlaPolicyConfiguration : IEntityTypeConfiguration<SlaPolicy>
{
    public void Configure(EntityTypeBuilder<SlaPolicy> b)
    {
        b.ToTable("SlaPolicies");
        b.HasIndex(x => new { x.OrganizationId, x.Priority }).IsUnique();
    }
}

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> b)
    {
        b.ToTable("Plans");
        b.Property(x => x.Name).HasMaxLength(50).IsRequired();
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        b.HasIndex(x => x.Tier).IsUnique();
    }
}

internal sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> b)
    {
        b.ToTable("Subscriptions");
        b.HasOne(x => x.Organization).WithOne(o => o.Subscription)
            .HasForeignKey<Subscription>(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.OrganizationId).IsUnique();
        b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.ExternalCustomerId).HasMaxLength(128);
        b.Property(x => x.ExternalSubscriptionId).HasMaxLength(128);
        b.HasIndex(x => x.Status);
    }
}

internal sealed class BillingRecordConfiguration : IEntityTypeConfiguration<BillingRecord>
{
    public void Configure(EntityTypeBuilder<BillingRecord> b)
    {
        b.ToTable("BillingRecords");
        b.Property(x => x.InvoiceNumber).HasMaxLength(32).IsRequired();
        b.HasIndex(x => x.InvoiceNumber).IsUnique();
        b.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        b.Property(x => x.ExternalInvoiceId).HasMaxLength(128);
        b.HasOne<Subscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Plan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.OrganizationId, x.PeriodStart });
    }
}
