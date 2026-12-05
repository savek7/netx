using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Tools.Http.Validation;

internal sealed class RequestValidationFilter(Func<EndpointFilterInvocationContext, object?> getRequest, Type validatorType) : IEndpointFilter
{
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
            : TypedResults.ValidationProblem(validation.ToDictionary());
    }
}
