using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using FluentValidation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Modules.Defaults;
using Modules.Defaults.Application;
using Modules.Defaults.Domain;
using Modules.Defaults.Presentation;
using Modules.Defaults.PublicApi;
using Tools.Modularity;
using Tools.Mediation.MediatR;
using Tools.Results;
using Xunit;

namespace Modules.Defaults.Tests;

public sealed class ModuleTests
{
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
        Assert.Equal(ErrorCategory.NotFound, (await api.FindByIdAsync(Guid.NewGuid())).Errors[0].Category);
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
        using HttpResponseMessage response = await client.PostAsJsonAsync("/default/examples", new { Name = "From HTTP" });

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

        using HttpResponseMessage response = await client.PostAsync(new Uri("/default/examples", UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        ValidationProblemDetails? problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        KeyValuePair<string, string[]> error = Assert.Single(problem.Errors);
        Assert.Equal("Name", error.Key);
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

        using HttpResponseMessage response = await client.PostAsJsonAsync("/default/examples", new { Name = "Without validator" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"name":42}""")]
    public async Task CreatePreservesBadRequestForUnreadableJson(string json)
    {
        await using TestFactory factory = new("Development");
        using HttpClient client = factory.CreateClient();
        using StringContent content = new(json, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(new Uri("/default/examples", UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("Microsoft.AspNetCore.Http.BadHttpRequestException:", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, factory.Repository.Count);
    }

    [Fact]
    public async Task CreateRejectsXmlWithoutSaving()
    {
        await using TestFactory factory = new("Development");
        using HttpClient client = factory.CreateClient();
        using StringContent content = new("<example><name>Example</name></example>", Encoding.UTF8, "application/xml");

        using HttpResponseMessage response = await client.PostAsync(new Uri("/default/examples", UriKind.Relative), content);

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
        JsonNode? validationProblem = post["responses"]!["400"]?["content"]?["application/problem+json"]?["schema"];
        Assert.NotNull(validationProblem);
        Assert.Equal("#/components/schemas/HttpValidationProblemDetails", (string?)validationProblem["$ref"]);
        JsonNode? errorMessages = runtime["components"]!["schemas"]!["HttpValidationProblemDetails"]?["properties"]?["errors"]?["additionalProperties"];
        Assert.NotNull(errorMessages);
        Assert.Equal("array", (string?)errorMessages["type"]);
        Assert.Equal("string", (string?)errorMessages["items"]?["type"]);
        Assert.Equal("uuid", (string?)get["parameters"]![0]!["schema"]!["format"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)get["parameters"]![0]!["description"]));
        Assert.NotNull(get["responses"]!["200"]!["content"]!["application/json"]!["schema"]);
        Assert.Null(get["responses"]!["400"]);
        Assert.NotNull(get["responses"]!["404"]);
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
        using HttpResponseMessage post = await client.PostAsJsonAsync("/default/examples", new { Name = "Example" });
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

    private sealed class FakeExampleRepository : IExampleRepository
    {
        private readonly ConcurrentDictionary<Guid, Example> examples = new();

        public int Count => examples.Count;

        public Task AddAsync(Example example, CancellationToken cancellationToken = default)
        {
            examples[example.Id] = example;
            return Task.CompletedTask;
        }
        public Task<Example?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(examples.GetValueOrDefault(id));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record HttpExample(Guid Id, string Name);
}
