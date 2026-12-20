using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Tools.Http.Errors;

namespace Tools.Http.Validation;

internal sealed class RequestValidationFilter(
    Func<EndpointFilterInvocationContext, object?> getRequest, Type validatorType, JsonPropertyPathMapper pathMapper) : IEndpointFilter
{
    private readonly Func<EndpointFilterInvocationContext, object?> getRequest = getRequest;
    private readonly Type validatorType = validatorType;
    private readonly JsonPropertyPathMapper pathMapper = pathMapper;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        if (http.Response.StatusCode >= StatusCodes.Status400BadRequest || getRequest(context) is not object request)
        {
            return await next(context).ConfigureAwait(false);
        }

        IValidator validator = (IValidator)http.RequestServices.GetRequiredService(validatorType);
        ValidationResult validation = await validator.ValidateAsync(new ValidationContext<object>(request), http.RequestAborted).ConfigureAwait(false);

        return validation.IsValid
            ? await next(context).ConfigureAwait(false)
            : new RequestValidationProblemResult(validation.Errors
                .GroupBy(error => pathMapper.Map(error.PropertyName), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).ToArray(), StringComparer.Ordinal));
    }
}
