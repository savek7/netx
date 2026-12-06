using Modules.Defaults.PublicApi;
using Tools.Mediation.Abstractions;
using Tools.Results;
using System.ComponentModel;
using System.Text.Json.Nodes;
using Modules.Defaults.Application;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Tools.Http.Errors;

namespace Modules.Defaults.Presentation;

internal readonly record struct CreateExampleRequest(string? Name);
internal sealed record ExampleResponse(Guid Id, string Name);

internal static class ExampleEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/default/examples");
        group.MapPost("/", Create)
            .WithSummary("Create an example")
            .WithDescription("Creates an example with a nonblank name. The response contains the created record and its Location header.")
            .AddOpenApiOperationTransformer((operation, context, cancellationToken) =>
            {
                operation.RequestBody!.Content!["application/json"].Example = new JsonObject { ["name"] = "Example" };
                operation.Responses!["201"].Description = "Created; the Location header identifies the new record.";
                operation.Responses["400"].Description = "The name is blank or missing. Validation messages are listed under errors.name.";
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

    private static async Task<Results<Created<ExampleResponse>, BadRequest>> Create(ICommandMediator mediator, CreateExampleRequest request, CancellationToken cancellationToken)
    {
        Result<ExampleRecord> result = await mediator.SendAsync(new CreateExample(request.Name), cancellationToken);

        if (result.IsSuccess)
        {
            ExampleRecord example = result.Value;
            return TypedResults.Created($"/default/examples/{example.Id}", new ExampleResponse(example.Id, example.Name));
        }

        if (result.Errors.All(error => error.Category == ErrorCategory.Validation))
        {
            return TypedResults.BadRequest();
        }

        throw new InvalidOperationException("Unexpected error while creating an example.");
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

