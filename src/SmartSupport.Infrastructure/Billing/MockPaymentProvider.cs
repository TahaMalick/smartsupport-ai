using Microsoft.Extensions.Logging;
using SmartSupport.Application.Features.Billing;
using SmartSupport.Domain.Entities;

namespace SmartSupport.Infrastructure.Billing;

/// <summary>
/// DEVELOPMENT MOCK. No money moves and no card data is involved: every plan change "succeeds"
/// and returns fake provider ids prefixed with "mock_". Replace with a real provider (for example a
/// Stripe implementation of IPaymentProvider that uses Stripe Checkout and webhooks) for production.
/// </summary>
public sealed class MockPaymentProvider(ILogger<MockPaymentProvider> logger) : IPaymentProvider
{
    public string Name => "Mock";

    public Task<PaymentResult> ChangePlanAsync(Guid organizationId, Plan plan, string? existingCustomerId, CancellationToken ct = default)
    {
        logger.LogInformation("[MOCK BILLING] Organization {OrganizationId} switched to {Plan} ({Price} {Currency}/month). No payment was taken.",
            organizationId, plan.Name, plan.MonthlyPrice, plan.Currency);

        return Task.FromResult(new PaymentResult(
            Succeeded: true,
            ExternalCustomerId: existingCustomerId ?? $"mock_cus_{organizationId:N}"[..24],
            ExternalSubscriptionId: $"mock_sub_{Guid.NewGuid():N}"[..24],
            ExternalInvoiceId: plan.MonthlyPrice > 0 ? $"mock_in_{Guid.NewGuid():N}"[..23] : null,
            Error: null));
    }
}
