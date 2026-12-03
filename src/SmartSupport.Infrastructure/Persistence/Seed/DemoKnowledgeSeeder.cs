using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Files;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Infrastructure.Persistence.Seed;

/// <summary>
/// Demo help articles for each demo tenant, stored as Markdown files and left Pending: the indexing worker
/// picks them up at startup, so the assistant answers from them with whichever AI provider is configured.
/// Each tenant gets different content, which makes cross-tenant isolation of answers easy to demonstrate.
/// </summary>
internal static class DemoKnowledgeSeeder
{
    private sealed record Article(string Title, string Category, DocumentVisibility Visibility, string Markdown);

    public static async Task SeedAsync(AppDbContext db, IFileStorage storage, Organization org, Guid uploadedById, CancellationToken ct)
    {
        if (await db.KnowledgeDocuments.IgnoreQueryFilters().AnyAsync(d => d.OrganizationId == org.Id, ct)) return;

        var categories = await db.DocumentCategories.IgnoreQueryFilters()
            .Where(c => c.OrganizationId == org.Id)
            .ToDictionaryAsync(c => c.Name, c => c.Id, ct);

        var articles = org.Slug == "acme" ? Acme : Globex;
        foreach (var article in articles)
        {
            var bytes = Encoding.UTF8.GetBytes(article.Markdown.Trim() + "\n");
            var document = new KnowledgeDocument
            {
                OrganizationId = org.Id,
                Title = article.Title,
                FileName = Slug(article.Title) + ".md",
                ContentType = "text/markdown",
                SizeBytes = bytes.LongLength,
                ContentHash = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                Visibility = article.Visibility,
                CategoryId = categories.TryGetValue(article.Category, out var categoryId) ? categoryId : null,
                Status = DocumentStatus.Pending,
                UploadedById = uploadedById
            };
            document.StorageKey = $"{org.Id:N}/knowledge/{document.Id:N}/{document.FileName}";

            using (var stream = new MemoryStream(bytes, writable: false))
                await storage.SaveAsync(document.StorageKey, stream, ct);
            db.KnowledgeDocuments.Add(document);
        }

        await db.SaveChangesAsync(ct);
    }

    private static string Slug(string title) =>
        string.Join('-', title.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length > 0));

    private static readonly Article[] Acme =
    [
        new("Getting started with Acme Cloud", "Getting Started", DocumentVisibility.Public, """
            # Getting started with Acme Cloud

            ## Create your first server
            Sign in to the Acme Cloud console and choose Create, then Server. Pick a region close to your users,
            a size (the Small plan has 2 vCPUs and 4 GB of memory) and an operating system image. Your server is
            ready in about 60 seconds and you receive its IP address by email.

            ## Connect with SSH
            Add your public SSH key under Account, then SSH keys, before creating the server. Connect with
            ssh root@your-server-ip. Password login is disabled by default for security.

            ## Regions
            Acme Cloud runs data centers in Frankfurt, London, New York, Singapore and Sydney. You can move a
            server to another region by creating a snapshot and restoring it in the new region.
            """),
        new("Billing, invoices and refunds", "Billing & Plans", DocumentVisibility.Public, """
            # Billing, invoices and refunds

            ## How billing works
            Servers are billed by the hour, capped at the monthly price. Invoices are issued on the first day of
            each month and are paid automatically with the card on file. You can download every invoice as a PDF
            from Billing, then Invoices.

            ## Refund policy
            New accounts can request a full refund within 14 days of their first payment. After 14 days we refund
            unused prepaid credit only. To request a refund, open a ticket in the Billing category with your invoice
            number. Refunds are returned to the original payment method within 5 to 10 business days.

            ## Changing your plan
            Upgrades take effect immediately and are prorated. Downgrades take effect at the start of the next
            billing month.
            """),
        new("Resetting your password and two-factor authentication", "Troubleshooting", DocumentVisibility.Public, """
            # Resetting your password and two-factor authentication

            ## Forgot your password
            On the sign-in page choose Forgot password and enter your account email. The reset link is valid for
            2 hours. If the email doesn't arrive within 10 minutes, check your spam folder.

            ## Lost your two-factor device
            Use one of the backup codes you saved when you enabled two-factor authentication. If you have no backup
            codes, contact support from your account email address; for your security we verify ownership before
            disabling two-factor authentication, which can take up to one business day.
            """),
        new("Outage and incident response runbook", "Troubleshooting", DocumentVisibility.Internal, """
            # Outage and incident response runbook (internal)

            ## Severity levels
            Sev 1 means a full region outage: page the on-call engineer immediately and post on the status page
            within 15 minutes. Sev 2 means degraded performance for more than 10 percent of customers in a region.
            Sev 3 is a single-customer issue handled through normal tickets.

            ## Service credits
            For Sev 1 incidents longer than 1 hour, agents may offer a service credit of 10 percent of the monthly
            server cost without manager approval. Larger credits need approval from the Head of Customer Experience.
            """)
    ];

    private static readonly Article[] Globex =
    [
        new("Shipping and delivery", "Getting Started", DocumentVisibility.Public, """
            # Shipping and delivery

            ## Delivery times
            Standard delivery takes 3 to 5 business days and is free on orders over 50 dollars. Express delivery
            takes 1 to 2 business days and costs 9.99 dollars. Orders placed before 2 pm ship the same day.

            ## Tracking your order
            You receive a tracking link by email as soon as your parcel ships. You can also find it under
            My account, then Orders.

            ## International shipping
            Globex Retail ships to the United States, Canada and the United Kingdom. Customs duties for orders
            outside the United States are paid by the customer on delivery.
            """),
        new("Returns and exchanges", "Billing & Plans", DocumentVisibility.Public, """
            # Returns and exchanges

            ## Return window
            You can return unused items in their original packaging within 30 days of delivery. Sale items marked
            final sale can't be returned.

            ## How to return an item
            Go to My account, then Orders, choose the order and select Return items. Print the prepaid return label
            and drop the parcel at any carrier location. Your refund is issued to the original payment method within
            5 business days after the item arrives at our warehouse.

            ## Exchanges
            To exchange a size or color, return the original item and place a new order; this is the fastest way to
            get the new item.
            """),
        new("Damaged or missing items", "Troubleshooting", DocumentVisibility.Public, """
            # Damaged or missing items

            If an item arrives damaged, take a photo of the item and the packaging and open a ticket within 7 days of
            delivery. We send a free replacement or a full refund, whichever you prefer.

            If your tracking shows delivered but you can't find the parcel, check with neighbours and your building
            reception, then contact us within 14 days. We open an investigation with the carrier, which takes up to
            5 business days.
            """)
    ];
}
