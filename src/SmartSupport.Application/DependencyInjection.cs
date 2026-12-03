using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SmartSupport.Application.Common;
using SmartSupport.Application.Features.Analytics;
using SmartSupport.Application.Features.Assistant;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Application.Features.Billing;
using SmartSupport.Application.Features.Conversations;
using SmartSupport.Application.Features.Invitations;
using SmartSupport.Application.Features.Knowledge;
using SmartSupport.Application.Features.Organizations;
using SmartSupport.Application.Features.Notifications;
using SmartSupport.Application.Features.Platform;
using SmartSupport.Application.Features.Taxonomy;
using SmartSupport.Application.Features.Team;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Application.Features.Users;

namespace SmartSupport.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        services.AddScoped<IPlanLimitService, PlanLimitService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IInvitationService, InvitationService>();
        services.AddScoped<IPlatformService, PlatformService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<ITicketService, TicketService>();
        services.AddScoped<ITaxonomyService, TaxonomyService>();
        services.AddScoped<ITeamDirectoryService, TeamDirectoryService>();
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        services.AddScoped<IConversationService, ConversationService>();
        services.AddScoped<IBillingService, BillingService>();
        services.AddScoped<IAiUsageService, AiUsageService>();
        services.AddScoped<IAssistantService, AssistantService>();
        services.AddScoped<IKnowledgeService, KnowledgeService>();
        services.AddScoped<IDocumentIndexer, DocumentIndexer>();

        return services;
    }
}
