using Modules.Defaults.PublicApi;
using Tools.Mediation.Abstractions;
using Tools.Results;
using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Modules.Defaults.Application;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Tools.Http.Errors;

namespace Modules.Defaults.Presentation;

internal readonly record struct CreateExampleRequest([property: JsonPropertyName("name")] string? Name);
internal sealed record ExampleResponse(Guid Id, string Name);

internal static class ExampleEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/default/examples");
        group.MapPost("/", Create)
            .WithSummary("Create an example")
            .WithDescription("Creates an example with a nonblank name. The response contains the created record and its Location header.")
            .Produces<ExampleResponse>(StatusCodes.Status201Created)
            .Produces<HttpValidationErrorProblem>(StatusCodes.Status400BadRequest, "application/problem+json")
            .AddOpenApiOperationTransformer((operation, context, cancellationToken) =>
            {
                operation.RequestBody!.Content!["application/json"].Example = new JsonObject { ["name"] = "Example" };
                operation.Responses!["201"].Description = "Created; the Location header identifies the new record.";
                operation.Responses["400"].Description = "A missing or blank name produces validation messages under errors.name. Unreadable JSON produces a general problem without errors.";
                OpenApiMediaType content = operation.Responses["400"].Content!["application/problem+json"];
                content.Schema = new OpenApiSchema
                {
                    OneOf =
                    [
                        content.Schema!,
                        new OpenApiSchema
                        {
                            AllOf =
                            [
                                new OpenApiSchemaReference(nameof(HttpErrorProblem), context.Document),
                                new OpenApiSchema { Not = new OpenApiSchema { Required = new HashSet<string>(StringComparer.Ordinal) { "errors" } } }
                            ]
                        }
                    ]
                };
                return Task.CompletedTask;
            });
        group.MapGet("/{id:guid}", Get)
            .WithSummary("Get an example")
            .WithDescription("Returns an example by its identifier.")
            .Produces<ExampleResponse>(StatusCodes.Status200OK)
            .Produces<HttpErrorProblem>(StatusCodes.Status404NotFound, "application/problem+json")
            .AddOpenApiOperationTransformer((operation, context, cancellationToken) =>
            {
                operation.Responses!["200"].Description = "The requested example.";
                operation.Responses["404"].Description = $"No example exists with this identifier. Problem type: {ExampleProblemTypes.NotFoundType}.";
                return Task.CompletedTask;
            });
    }

    private static async Task<IResult> Create(
        ICommandMediator mediator, CreateExampleRequest request, IOptions<JsonOptions> jsonOptions, CancellationToken cancellationToken)
    {
        Result<ExampleRecord> result = await mediator.SendAsync(new CreateExample(request.Name), cancellationToken);

        if (result.IsSuccess)
        {
            ExampleRecord example = result.Value;
            return TypedResults.Created($"/default/examples/{example.Id}", new ExampleResponse(example.Id, example.Name));
        }

        Error primaryError = result.PrimaryError!;
        Dictionary<string, string[]>? errors = null;
        if (primaryError.Code == ExampleErrors.InvalidName.Code)
        {
            JsonPropertyPathMapper mapper = new(typeof(CreateExampleRequest), jsonOptions.Value.SerializerOptions);
            errors = new(StringComparer.Ordinal) { [mapper.Map(nameof(CreateExampleRequest.Name))] = [primaryError.Description] };
        }
        return new ErrorProblemResult(primaryError, ExampleProblemTypes.ByCode, errors);
    }

    private static async Task<IResult> Get([Description("The GUID of the example to retrieve.")] Guid id, IQueryMediator mediator, CancellationToken cancellationToken)
    {
        Result<ExampleRecord> result = await mediator.QueryAsync(new GetExampleById(id), cancellationToken);

        if (result.IsSuccess)
        {
            return TypedResults.Ok(new ExampleResponse(result.Value.Id, result.Value.Name));
        }

        return new ErrorProblemResult(result.PrimaryError!, ExampleProblemTypes.ByCode);
    }
}

