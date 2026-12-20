using System.Reflection;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tools.Http.Errors;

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

        Func<EndpointFilterInvocationContext, object?>? getRequest = FindBodyAccessor(endpoint, context.MethodInfo, bodyType);
        if (getRequest is null)
        {
            return next;
        }

        JsonOptions jsonOptions = context.ApplicationServices.GetRequiredService<IOptions<JsonOptions>>().Value;
        RequestValidationFilter filter = new(getRequest, validatorType, new JsonPropertyPathMapper(bodyType, jsonOptions.SerializerOptions));
        endpoint.Metadata.Add(new ProducesResponseTypeMetadata(
            StatusCodes.Status400BadRequest, typeof(HttpValidationErrorProblem), ["application/problem+json"]));

        return invocation => filter.InvokeAsync(invocation, next);
    }

    private static Func<EndpointFilterInvocationContext, object?>? FindBodyAccessor(
        EndpointBuilder endpoint, MethodInfo handler, Type bodyType)
    {
        ParameterInfo? bodyParameter = FindBodyParameter(endpoint, bodyType);
        if (bodyParameter is null)
        {
            return null;
        }

        if (bodyParameter.Member is not PropertyInfo property)
        {
            int bodyIndex = bodyParameter.Position;
            return invocation => invocation.Arguments[bodyIndex];
        }

        ParameterInfo? container = handler.GetParameters().FirstOrDefault(parameter =>
            parameter.ParameterType == property.ReflectedType && parameter.IsDefined(typeof(AsParametersAttribute)));
        if (container is null)
        {
            return null;
        }

        int containerIndex = container.Position;
        return invocation => invocation.Arguments[containerIndex] is object argument ? property.GetValue(argument) : null;
    }

    private static ParameterInfo? FindBodyParameter(EndpointBuilder endpoint, Type bodyType)
    {
        ParameterInfo? inferredBody = null;
        foreach (IParameterBindingMetadata binding in endpoint.Metadata.OfType<IParameterBindingMetadata>())
        {
            ParameterInfo parameter = binding.ParameterInfo;
            if (parameter.ParameterType != bodyType)
            {
                continue;
            }

            object[] attributes = parameter.GetCustomAttributes(inherit: true);
            if (attributes.Any(attribute => attribute is IFromBodyMetadata))
            {
                return parameter;
            }

            if (inferredBody is null && !binding.HasTryParse && !binding.HasBindAsync && !attributes.Any(attribute =>
                attribute is IFromRouteMetadata or IFromQueryMetadata or IFromHeaderMetadata or IFromServiceMetadata
                    or FromKeyedServicesAttribute or IFromFormMetadata or AsParametersAttribute))
            {
                inferredBody = parameter;
            }
        }

        return inferredBody;
    }
}
