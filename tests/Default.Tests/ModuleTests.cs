using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Collections.Concurrent;
using FluentValidation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Modules.Defaults;
using Modules.Defaults.Application;
using Modules.Defaults.Domain;
using Modules.Defaults.Presentation;
using Modules.Defaults.PublicApi;
using Tools.Modularity;
using Tools.Mediation.MediatR;
using Tools.Results;
using Tools.Http.Errors;
using Xunit;

namespace Modules.Defaults.Tests;

public sealed class ModuleTests
{
    private static readonly Uri examplesUri = new("/default/examples", UriKind.Relative);

    [Fact]
    public async Task PublicApiCreatesAndReadsRecordsFromTheContainer()
    {
        IModule module = DefaultModule.Create();
        Assert.Equal("Default", module.Id);
        Assert.Equal("Migrations", module.MigrationsTableName);
        Assert.Empty(module.RequiredDependencies);
        ServiceCollection services = new();
        services.AddMediation();
        module.RegisterServices(services);
        FakeExampleRepository repository = new();
        services.AddSingleton<IExampleRepository>(repository);
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IExampleApi api = scope.ServiceProvider.GetRequiredService<IExampleApi>();

        ExampleRecord created = (await api.CreateAsync("From module")).Value;

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal(created, (await api.FindByIdAsync(created.Id)).Value);
        Result<ExampleRecord> missing = await api.FindByIdAsync(Guid.NewGuid());
        Assert.Equal(ErrorCategory.NotFound, missing.PrimaryError?.Category);
        Assert.Equal("example.not_found", missing.PrimaryError?.Code);
        Assert.Equal(missing.PrimaryError, Assert.Single(missing.Errors));
        foreach (string? invalidName in new string?[] { null, "", "  " })
        {
            Result<ExampleRecord> invalid = await api.CreateAsync(invalidName);
            Assert.True(invalid.IsFailure);
            Error error = Assert.Single(invalid.Errors);
            Assert.Equal(ErrorCategory.Validation, error.Category);
            Assert.Equal("example.invalid_name", error.Code);
        }

        Assert.Equal(1, repository.Count);
    }

    [Fact]
    public async Task DevelopmentHttpAndPublicApiShareRecords()
    {
        await using WebApplicationFactory<Program> factory = new TestFactory("Development");
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage openApi = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
        using HttpResponseMessage response = await client.PostAsJsonAsync(examplesUri, new { Name = "From HTTP" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        HttpExample? created = await response.Content.ReadFromJsonAsync<HttpExample>();
        Assert.NotNull(created);
        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal("From HTTP", created.Name);
        Assert.NotNull(response.Headers.Location);
        Assert.Equal($"/default/examples/{created.Id}", response.Headers.Location.OriginalString);
        HttpExample? fetched = await client.GetFromJsonAsync<HttpExample>(response.Headers.Location);
        Assert.Equal(created, fetched);
        using IServiceScope scope = factory.Services.CreateScope();
        IExampleApi api = scope.ServiceProvider.GetRequiredService<IExampleApi>();
        Assert.Equal(created.Name, (await api.FindByIdAsync(created.Id)).Value.Name);

        ExampleRecord fromApi = (await api.CreateAsync("From API")).Value;
        HttpExample? fetchedFromApi = await client.GetFromJsonAsync<HttpExample>($"/default/examples/{fromApi.Id}");
        Assert.Equal(fromApi.Name, fetchedFromApi?.Name);
        using HttpResponseMessage missing = await client.GetAsync(new Uri($"/default/examples/{Guid.NewGuid()}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("application/problem+json", missing.Content.Headers.ContentType?.MediaType);
        JsonNode missingProblem = JsonNode.Parse(await missing.Content.ReadAsStringAsync())!;
        Assert.Equal("https://github.com/savek7/netx/blob/main/docs/http-problems/default.md#brak-obiektu-example", (string?)missingProblem["type"]);
        Assert.Equal("Example not found", (string?)missingProblem["title"]);
        Assert.Equal(404, (int?)missingProblem["status"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)missingProblem["traceId"]));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"name":null}""")]
    [InlineData("""{"name":""}""")]
    [InlineData("""{"name":" \t "}""")]
    public async Task CreateRejectsMissingOrBlankNameWithoutSaving(string json)
    {
        await using TestFactory factory = new("Development");
        using HttpClient client = factory.CreateClient();
        using StringContent content = new(json, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(examplesUri, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        ValidationProblemDetails? problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.NotNull(problem);
        Assert.Equal("https://github.com/savek7/netx/blob/main/docs/http-problems/README.md#walidacja-zadania", problem.Type);
        Assert.Equal("One or more validation errors occurred.", problem.Title);
        Assert.Equal(400, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Extensions["traceId"]?.ToString()));
        KeyValuePair<string, string[]> error = Assert.Single(problem.Errors);
        Assert.Equal("name", error.Key);
        Assert.NotEmpty(error.Value);
        Assert.All(error.Value, message => Assert.False(string.IsNullOrWhiteSpace(message)));
        Assert.Equal(0, factory.Repository.Count);
    }

    [Fact]
    public async Task CreateAcceptsJsonWithoutARegisteredRequestValidator()
    {
        await using TestFactory factory = new("Development");
        await using WebApplicationFactory<Program> withoutValidator = factory.WithWebHostBuilder(
            builder => builder.ConfigureServices(services => services.RemoveAll<IValidator<CreateExampleRequest>>()));
        using HttpClient client = withoutValidator.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(examplesUri, new { Name = "Without validator" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task CreateMapsUseCaseValidationToTheNameField()
    {
        await using TestFactory factory = new("Development");
        await using WebApplicationFactory<Program> withoutValidator = factory.WithWebHostBuilder(
            builder => builder.ConfigureServices(services => services.RemoveAll<IValidator<CreateExampleRequest>>()));
        using HttpClient client = withoutValidator.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(examplesUri, new { Name = "  " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonNode problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal("https://github.com/savek7/netx/blob/main/docs/http-problems/default.md#niepoprawna-nazwa-example", (string?)problem["type"]);
        Assert.Equal("Invalid example name", (string?)problem["title"]);
        Assert.Equal(400, (int?)problem["status"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)problem["traceId"]));
        Assert.Equal("Example name must not be blank.", (string?)problem["errors"]?["name"]?[0]);
        Assert.Equal(0, factory.Repository.Count);
    }

    [Fact]
    public async Task CreateMapsUseCaseValidationToTheConfiguredJsonField()
    {
        await using TestFactory factory = new("Development");
        await using WebApplicationFactory<Program> customized = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IValidator<CreateExampleRequest>>();
                services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolver = new DefaultJsonTypeInfoResolver
                {
                    Modifiers =
                    {
                        contract =>
                        {
                            if (contract.Type == typeof(CreateExampleRequest))
                            {
                                contract.Properties.Single(property => property.Name == "name").Name = "nazwa";
                            }
                        }
                    }
                });
            }));
        using HttpClient client = customized.CreateClient();
        using StringContent content = new("""{"nazwa":" "}""", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(examplesUri, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonNode problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal("Example name must not be blank.", (string?)problem["errors"]?["nazwa"]?[0]);
        Assert.Null(problem["errors"]?["name"]);
        Assert.Equal(0, factory.Repository.Count);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"name":42}""")]
    public async Task CreateReturnsGeneralProblemForUnreadableJson(string json)
    {
        await using TestFactory factory = new("Development");
        using HttpClient client = factory.CreateClient();
        using StringContent content = new(json, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(examplesUri, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonNode problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        AssertGeneralProblem(problem, HttpStatusCode.BadRequest);
        Assert.Equal("The request could not be read.", (string?)problem["detail"]);
        Assert.Null(problem["errors"]);
        Assert.DoesNotContain("Exception", problem.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, factory.Repository.Count);
    }

    [Fact]
    public async Task UnknownRouteReturnsProblemEvenWhenHtmlIsRequested()
    {
        await using TestFactory factory = new("Development");
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");

        using HttpResponseMessage response = await client.GetAsync(new Uri("/unknown-route", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonNode problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        AssertGeneralProblem(problem, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ProblemFieldsKeepTheirContractNamesWithCustomJsonNaming()
    {
        await using TestFactory factory = new("Development");
        await using WebApplicationFactory<Program> withCustomJson = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower)));
        using HttpClient client = withCustomJson.CreateClient();

        using HttpResponseMessage missing = await client.GetAsync(new Uri($"/default/examples/{Guid.NewGuid()}", UriKind.Relative));
        using HttpResponseMessage unknown = await client.GetAsync(new Uri("/unknown-route", UriKind.Relative));
        using HttpResponseMessage invalid = await client.PostAsJsonAsync(examplesUri, new { Name = "" });

        JsonNode missingProblem = JsonNode.Parse(await missing.Content.ReadAsStringAsync())!;
        JsonNode unknownProblem = JsonNode.Parse(await unknown.Content.ReadAsStringAsync())!;
        JsonNode validationProblem = JsonNode.Parse(await invalid.Content.ReadAsStringAsync())!;
        JsonNode openApi = JsonNode.Parse(await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative)))!;
        JsonNode problemSchema = openApi["components"]!["schemas"]!["HttpErrorProblem"]!;

        foreach (string field in new[] { "type", "title", "status", "traceId" })
        {
            Assert.NotNull(missingProblem[field]);
            Assert.NotNull(problemSchema["properties"]?[field]);
            Assert.Contains(problemSchema["required"]!.AsArray(), value => (string?)value == field);
        }

        Assert.False(string.IsNullOrWhiteSpace((string?)missingProblem["traceId"]));
        Assert.Null(missingProblem["trace_id"]);
        Assert.Null(problemSchema["properties"]?["trace_id"]);
        AssertGeneralProblem(unknownProblem, HttpStatusCode.NotFound);
        Assert.False(string.IsNullOrWhiteSpace((string?)validationProblem["traceId"]));
        Assert.Null(validationProblem["trace_id"]);
        Assert.NotNull(validationProblem["errors"]?["name"]);
    }

    [Theory]
    [InlineData(ErrorCategory.Validation, 400)]
    [InlineData(ErrorCategory.NotFound, 404)]
    [InlineData(ErrorCategory.Conflict, 409)]
    [InlineData(ErrorCategory.BusinessRule, 422)]
    public async Task PrimaryErrorDeterminesHttpStatusAndProblemType(ErrorCategory category, int expectedStatus)
    {
        await using TestFactory factory = new("Development");
        await using WebApplicationFactory<Program> withErrors = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new ErrorResultStartupFilter(category))));
        using HttpClient client = withErrors.CreateClient();
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");

        using HttpResponseMessage response = await client.GetAsync(new Uri("/test-error", UriKind.Relative));

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonNode problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal("https://example.test/problems/selected", (string?)problem["type"]);
        Assert.Equal("Selected error", (string?)problem["title"]);
        Assert.Equal(expectedStatus, (int?)problem["status"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)problem["traceId"]));
        Assert.Null(problem["errors"]);
    }

    [Fact]
    public async Task UnsupportedMethodReturnsProblemAndPreservesAllow()
    {
        await using TestFactory factory = new("Development");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PutAsync(examplesUri, null);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Contains("POST", response.Content.Headers.Allow);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonNode problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        AssertGeneralProblem(problem, HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task HeadForUnknownRouteHasStatusAndHeadersButNoBody()
    {
        await using TestFactory factory = new("Development");
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Head, new Uri("/unknown-route", UriKind.Relative));

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task UnhandledExceptionReturnsSafeProblemAndLogsExceptionWithTraceId()
    {
        await using TestFactory factory = new("Development");
        using CapturingLoggerProvider logs = new();
        await using WebApplicationFactory<Program> failing = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IExampleRepository>();
                services.AddSingleton<IExampleRepository>(new FailingExampleRepository());
                services.RemoveAll<ILoggerFactory>();
                services.AddSingleton<ILoggerFactory>(_ => new LoggerFactory(new[] { logs }));
            });
        });
        using HttpClient client = failing.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri($"/default/examples/{Guid.NewGuid()}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        string body = await response.Content.ReadAsStringAsync();
        JsonNode problem = JsonNode.Parse(body)!;
        AssertGeneralProblem(problem, HttpStatusCode.InternalServerError);
        Assert.DoesNotContain(FailingExampleRepository.ExceptionMessage, body, StringComparison.Ordinal);
        string traceId = (string)problem["traceId"]!;
        Assert.Contains(logs.Entries, entry =>
            entry.Exception?.Message == FailingExampleRepository.ExceptionMessage &&
            entry.Message.Contains(traceId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoContentSuccessRemainsEmpty()
    {
        await using TestFactory factory = new("Development");
        await using WebApplicationFactory<Program> withNoContent = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new NoContentStartupFilter())));
        using HttpClient client = withNoContent.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/test-no-content", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task CreateRejectsXmlWithoutSaving()
    {
        await using TestFactory factory = new("Development");
        using HttpClient client = factory.CreateClient();
        using StringContent content = new("<example><name>Example</name></example>", Encoding.UTF8, "application/xml");

        using HttpResponseMessage response = await client.PostAsync(examplesUri, content);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, factory.Repository.Count);
    }

    [Fact]
    public async Task DevelopmentExposesScalarReference()
    {
        await using WebApplicationFactory<Program> factory = new TestFactory("Development");
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage entry = await client.GetAsync(new Uri("/scalar", UriKind.Relative));
        using HttpResponseMessage response = await client.GetAsync(new Uri("/scalar/v1", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, entry.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task OpenApiContractMatchesBuildArtifact()
    {
        await using WebApplicationFactory<Program> factory = new TestFactory("Development");
        using HttpClient client = factory.CreateClient();
        JsonNode runtime = JsonNode.Parse(await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative)))!;
        string artifactPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Web/obj/openapi/netx.json"));
        JsonNode artifact = JsonNode.Parse(await File.ReadAllTextAsync(artifactPath))!;
        JsonNode post = runtime["paths"]!["/default/examples"]!["post"]!;
        JsonNode get = runtime["paths"]!["/default/examples/{id}"]!["get"]!;
        Assert.False(string.IsNullOrWhiteSpace((string?)post["description"]));
        Assert.Equal("Example", (string?)post["requestBody"]!["content"]!["application/json"]!["example"]!["name"]);
        Assert.NotNull(post["responses"]!["201"]!["content"]!["application/json"]!["schema"]);
        JsonArray alternatives = post["responses"]!["400"]!["content"]!["application/problem+json"]!["schema"]!["oneOf"]!.AsArray();
        Assert.Equal(2, alternatives.Count);
        Assert.Contains(alternatives, schema => (string?)schema?["$ref"] == "#/components/schemas/HttpValidationErrorProblem");
        JsonNode generalAlternative = Assert.Single(alternatives, schema => schema?["allOf"] is not null)!;
        JsonArray generalConstraints = generalAlternative["allOf"]!.AsArray();
        Assert.Contains(generalConstraints, schema => (string?)schema?["$ref"] == "#/components/schemas/HttpErrorProblem");
        Assert.Contains(generalConstraints, schema => schema?["not"]?["required"]?.AsArray().Any(field => (string?)field == "errors") == true);
        JsonNode validationProblem = runtime["components"]!["schemas"]!["HttpValidationErrorProblem"]!;
        foreach (string field in new[] { "type", "title", "status", "traceId", "errors" })
        {
            Assert.NotNull(validationProblem["properties"]?[field]);
            Assert.Contains(validationProblem["required"]!.AsArray(), value => (string?)value == field);
        }
        JsonNode? errorMessages = validationProblem["properties"]?["errors"]?["additionalProperties"];
        Assert.NotNull(errorMessages);
        Assert.Equal("array", (string?)errorMessages["type"]);
        Assert.Equal("string", (string?)errorMessages["items"]?["type"]);
        Assert.Equal("uuid", (string?)get["parameters"]![0]!["schema"]!["format"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)get["parameters"]![0]!["description"]));
        Assert.NotNull(get["responses"]!["200"]!["content"]!["application/json"]!["schema"]);
        Assert.Null(get["responses"]!["400"]);
        JsonNode? missingProblemSchema = get["responses"]!["404"]?["content"]?["application/problem+json"]?["schema"];
        Assert.NotNull(missingProblemSchema);
        Assert.Equal("#/components/schemas/HttpErrorProblem", (string?)missingProblemSchema["$ref"]);
        JsonNode missingProblem = runtime["components"]!["schemas"]!["HttpErrorProblem"]!;
        foreach (string field in new[] { "type", "title", "status", "traceId" })
        {
            Assert.NotNull(missingProblem["properties"]?[field]);
            Assert.Contains(missingProblem["required"]!.AsArray(), value => (string?)value == field);
        }
        Assert.Contains("https://github.com/savek7/netx/blob/main/docs/http-problems/default.md#brak-obiektu-example",
            (string?)get["responses"]!["404"]!["description"], StringComparison.Ordinal);
        Assert.NotNull(runtime["components"]!["schemas"]!["CreateExampleRequest"]!["properties"]!["name"]);
        Assert.NotNull(runtime["components"]!["schemas"]!["ExampleResponse"]!["properties"]!["id"]);
        Assert.True(JsonNode.DeepEquals(post, artifact["paths"]!["/default/examples"]!["post"]));
        Assert.True(JsonNode.DeepEquals(get, artifact["paths"]!["/default/examples/{id}"]!["get"]));
        Assert.True(JsonNode.DeepEquals(runtime["components"]!["schemas"], artifact["components"]!["schemas"]));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public async Task ExampleEndpointsAreUnavailableOutsideDevelopment(string environment)
    {
        await using WebApplicationFactory<Program> factory = new TestFactory(environment);
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage post = await client.PostAsJsonAsync(examplesUri, new { Name = "Example" });
        using HttpResponseMessage get = await client.GetAsync(new Uri($"/default/examples/{Guid.NewGuid()}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        foreach (string path in new[] { "/scalar", "/scalar/v1", "/openapi/v1.json" })
        {
            using HttpResponseMessage documentation = await client.GetAsync(new Uri(path, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, documentation.StatusCode);
        }
        Assert.Equal("OK", await client.GetStringAsync(new Uri("/", UriKind.Relative)));
        using IServiceScope scope = factory.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IExampleApi>());
    }

    private static void AssertGeneralProblem(JsonNode problem, HttpStatusCode status)
    {
        Assert.Equal("about:blank", (string?)problem["type"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)problem["title"]));
        Assert.Equal((int)status, (int?)problem["status"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)problem["traceId"]));
    }

    private sealed class TestFactory(string environment) : WebApplicationFactory<Program>
    {
        public FakeExampleRepository Repository { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IExampleRepository>();
                services.AddSingleton<IExampleRepository>(Repository);
            });
        }
    }

    private sealed class NoContentStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Path == "/test-no-content")
                {
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                    return;
                }

                await nextMiddleware(context);
            });
        };
    }

    private sealed class ErrorResultStartupFilter(ErrorCategory category) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Path == "/test-error")
                {
                    Error first = new("first", "First error", ErrorCategory.BusinessRule);
                    Error selected = new("selected", "Selected error", category);
                    Result result = Result.Failure(selected, [first, selected]);
                    Dictionary<string, ProblemType> types = new(StringComparer.Ordinal)
                    {
                        ["first"] = new("https://example.test/problems/first", "First error"),
                        ["selected"] = new("https://example.test/problems/selected", "Selected error")
                    };
                    await new ErrorProblemResult(result.PrimaryError!, types).ExecuteAsync(context);
                    return;
                }

                await nextMiddleware(context);
            });
        };
    }

    private sealed class FailingExampleRepository : IExampleRepository
    {
        public const string ExceptionMessage = "Sensitive exception detail";

        public Task AddAsync(Example example, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Example?> GetAsync(Guid publicId, CancellationToken cancellationToken = default) => throw new InvalidOperationException(ExceptionMessage);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentBag<(string Message, Exception? Exception)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);

        public void Dispose() { }

        private sealed class CapturingLogger(ConcurrentBag<(string Message, Exception? Exception)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                entries.Add((formatter(state, exception), exception));
            }
        }
    }

    private sealed class FakeExampleRepository : IExampleRepository
    {
        private readonly ConcurrentDictionary<Guid, Example> examples = new();

        public int Count => examples.Count;

        public Task AddAsync(Example example, CancellationToken cancellationToken = default)
        {
            if (example.PublicId == Guid.Empty)
            {
                example.PublicId = Guid.NewGuid();
            }

            examples[example.PublicId] = example;
            return Task.CompletedTask;
        }
        public Task<Example?> GetAsync(Guid publicId, CancellationToken cancellationToken = default) => Task.FromResult(examples.GetValueOrDefault(publicId));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record HttpExample(Guid Id, string Name);
}
