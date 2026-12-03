using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartSupport.Domain.Entities;

namespace SmartSupport.Infrastructure.Persistence.Configurations;

internal sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> b)
    {
        b.ToTable("Tickets");
        b.Property(x => x.Subject).HasMaxLength(200).IsRequired();
        b.Property(x => x.Description).HasMaxLength(20_000).IsRequired();

        b.HasIndex(x => new { x.OrganizationId, x.Number }).IsUnique();
        // Covering the most common list filters (status board, my tickets, SLA scan).
        b.HasIndex(x => new { x.OrganizationId, x.Status, x.Priority });
        b.HasIndex(x => new { x.OrganizationId, x.AssignedAgentId, x.Status });
        b.HasIndex(x => new { x.OrganizationId, x.CustomerId });
        b.HasIndex(x => new { x.OrganizationId, x.CreatedAt });
        b.HasIndex(x => new { x.OrganizationId, x.ResolutionDueAt });

        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.ClientSetNull);
        b.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.AssignedAgent).WithMany().HasForeignKey(x => x.AssignedAgentId).OnDelete(DeleteBehavior.ClientSetNull);
        b.HasOne<Conversation>().WithMany().HasForeignKey(x => x.SourceConversationId).OnDelete(DeleteBehavior.ClientSetNull);

        b.HasMany(x => x.Messages).WithOne().HasForeignKey(m => m.TicketId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Attachments).WithOne().HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Tags).WithOne(t => t.Ticket).HasForeignKey(t => t.TicketId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.History).WithOne().HasForeignKey(h => h.TicketId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TicketCategoryConfiguration : IEntityTypeConfiguration<TicketCategory>
{
    public void Configure(EntityTypeBuilder<TicketCategory> b)
    {
        b.ToTable("TicketCategories");
        b.Property(x => x.Name).HasMaxLength(64).IsRequired();
        b.Property(x => x.Description).HasMaxLength(256);
        b.Property(x => x.Color).HasMaxLength(7);
        b.HasIndex(x => new { x.OrganizationId, x.Name });
    }
}

internal sealed class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> b)
    {
        b.ToTable("Tags");
        b.Property(x => x.Name).HasMaxLength(40).IsRequired();
        b.Property(x => x.Color).HasMaxLength(7);
        b.HasIndex(x => new { x.OrganizationId, x.Name }).IsUnique();
    }
}

internal sealed class TicketTagConfiguration : IEntityTypeConfiguration<TicketTag>
{
    public void Configure(EntityTypeBuilder<TicketTag> b)
    {
        b.ToTable("TicketTags");
        b.HasKey(x => new { x.TicketId, x.TagId });
        b.HasOne(x => x.Tag).WithMany().HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.TagId);
    }
}

internal sealed class TicketMessageConfiguration : IEntityTypeConfiguration<TicketMessage>
{
    public void Configure(EntityTypeBuilder<TicketMessage> b)
    {
        b.ToTable("TicketMessages");
        b.Property(x => x.Body).HasMaxLength(20_000).IsRequired();
        b.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.ClientSetNull);
        b.HasIndex(x => new { x.TicketId, x.CreatedAt });
        // NO ACTION here: tickets already cascade to attachments; a second cascade path is invalid in SQL Server.
        b.HasMany(x => x.Attachments).WithOne().HasForeignKey(a => a.MessageId).OnDelete(DeleteBehavior.ClientSetNull);
    }
}

internal sealed class TicketAttachmentConfiguration : IEntityTypeConfiguration<TicketAttachment>
{
    public void Configure(EntityTypeBuilder<TicketAttachment> b)
    {
        b.ToTable("TicketAttachments");
        b.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        b.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
        b.Property(x => x.StorageKey).HasMaxLength(512).IsRequired();
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UploadedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TicketHistoryConfiguration : IEntityTypeConfiguration<TicketHistory>
{
    public void Configure(EntityTypeBuilder<TicketHistory> b)
    {
        b.ToTable("TicketHistory");
        b.Property(x => x.Action).HasMaxLength(64).IsRequired();
        b.Property(x => x.Field).HasMaxLength(64);
        b.Property(x => x.OldValue).HasMaxLength(512);
        b.Property(x => x.NewValue).HasMaxLength(512);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.ClientSetNull);
        b.HasIndex(x => new { x.TicketId, x.CreatedAt });
    }
}

internal sealed class TicketCounterConfiguration : IEntityTypeConfiguration<TicketCounter>
{
    public void Configure(EntityTypeBuilder<TicketCounter> b)
    {
        b.ToTable("TicketCounters");
        b.HasKey(x => x.OrganizationId);
        b.Property(x => x.OrganizationId).ValueGeneratedNever();
        b.HasOne<Organization>().WithOne().HasForeignKey<TicketCounter>(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}
