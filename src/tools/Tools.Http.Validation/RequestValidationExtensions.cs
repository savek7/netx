using System.Reflection;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Tools.Http.Validation;

public static class RequestValidationExtensions
{
    public static void AddRequestValidation(this RouteGroupBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // The filter factory runs after ASP.NET Core has inferred the request body metadata.
        ((IEndpointConventionBuilder)endpoints).Add(endpoint => endpoint.FilterFactories.Add(
            (context, next) => CreateFilter(endpoint, context, next)));
    }

    private static EndpointFilterDelegate CreateFilter(
        EndpointBuilder endpoint, EndpointFilterFactoryContext context, EndpointFilterDelegate next)
    {
        IAcceptsMetadata? body = endpoint.Metadata.OfType<IAcceptsMetadata>().FirstOrDefault();
        if (body?.RequestType is not Type bodyType || !body.ContentTypes.Contains("application/json", StringComparer.OrdinalIgnoreCase))
        {
            return next;
        }

        Type validatorType = typeof(IValidator<>).MakeGenericType(bodyType);
        if (!context.ApplicationServices.GetRequiredService<IServiceProviderIsService>().IsService(validatorType))
        {
            return next;
        }

        ParameterInfo? bodyParameter = FindBodyParameter(context.MethodInfo, bodyType);
        if (bodyParameter is null)
        {
            return next;
        }

        RequestValidationFilter filter = new(bodyParameter.Position, validatorType);
        endpoint.Metadata.Add(new ProducesResponseTypeMetadata(
            StatusCodes.Status400BadRequest, typeof(HttpValidationProblemDetails), ["application/problem+json"]));

        return invocation => filter.InvokeAsync(invocation, next);
    }

    private static ParameterInfo? FindBodyParameter(MethodInfo handler, Type bodyType)
    {
        ParameterInfo? inferredBody = null;
        foreach (ParameterInfo parameter in handler.GetParameters())
        {
            if (parameter.ParameterType != bodyType)
            {
                continue;
            }

            object[] attributes = parameter.GetCustomAttributes(inherit: true);
            if (attributes.Any(attribute => attribute is IFromBodyMetadata))
            {
                return parameter;
            }

            if (inferredBody is null && !attributes.Any(attribute =>
                attribute is IFromRouteMetadata or IFromQueryMetadata or IFromHeaderMetadata or IFromServiceMetadata
                    or FromKeyedServicesAttribute or IFromFormMetadata or AsParametersAttribute))
            {
                inferredBody = parameter;
            }
        }

        return inferredBody;
    }
}
