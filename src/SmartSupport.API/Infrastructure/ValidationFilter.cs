using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SmartSupport.API.Infrastructure;

/// <summary>
/// Runs the FluentValidation validator registered for each action argument (if any) before the
/// action executes, and turns failures into a 400 with field-level errors.
/// </summary>
public sealed class ValidationFilter(IServiceProvider services) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is not null)
                await ValidateAsync(services, argument, context.HttpContext.RequestAborted);
        }

        await next();
    }

    /// <summary>Validates <paramref name="model"/> with its registered validator, if any; throws on failure.</summary>
    public static async Task ValidateAsync(IServiceProvider services, object model, CancellationToken ct)
    {
        var validatorType = typeof(IValidator<>).MakeGenericType(model.GetType());
        if (services.GetService(validatorType) is not IValidator validator) return;

        var result = await validator.ValidateAsync(new ValidationContext<object>(model), ct);
        if (result.IsValid) return;

        var errors = result.Errors
            .GroupBy(e => JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

        throw new Application.Common.Exceptions.ValidationException(errors);
    }
}
