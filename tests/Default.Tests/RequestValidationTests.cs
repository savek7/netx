using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Tools.Http.Validation;
using Xunit;

namespace Modules.Defaults.Tests;

public sealed class RequestValidationTests
{
    [Theory]
    [InlineData("/contact")]
    [InlineData("/wrapped-contact")]
    public async Task ValidationErrorsKeepValidatorPathsAndCollectionIndexes(string path)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
        builder.Services.AddSingleton(new ContactRequest(new Contact("From DI"), []));
        builder.Services.AddScoped<IValidator<ContactRequest>>(_ => new ContactRequestValidator());

        await using WebApplication app = builder.Build();
        RouteGroupBuilder endpoints = app.MapGroup("");
        endpoints.AddRequestValidation();
        endpoints.MapPost("/contact", ([FromServices] ContactRequest _, [FromBody] ContactRequest request) => request);
        endpoints.MapPost("/wrapped-contact", ([AsParameters] ContactParameters parameters) => parameters.Body);
        await app.StartAsync();

        using HttpClient client = app.GetTestClient();
        using StringContent body = new(
            """{"primary_contact":{"email":""},"other_contacts":[{"email":"valid"},{"email":""}]}""",
            Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(new Uri(path, UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        ValidationProblemDetails? problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.NotNull(problem);
        Assert.Equal(2, problem.Errors.Count);
        Assert.Equal(2, problem.Errors["PrimaryContact.EmailAddress"].Length);
        Assert.Single(problem.Errors["OtherContacts[1].EmailAddress"]);
    }

    [SuppressMessage("Performance", "CA1812", Justification = "Created by Minimal APIs parameter binding.")]
    private sealed record ContactParameters([FromServices] ContactRequest Service, [FromBody] ContactRequest Body);

    [SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record ContactRequest(Contact PrimaryContact, IReadOnlyList<Contact> OtherContacts);

    [SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record Contact([property: JsonPropertyName("email")] string EmailAddress);

    private sealed class ContactRequestValidator : AbstractValidator<ContactRequest>
    {
        public ContactRequestValidator()
        {
            RuleFor(request => request.PrimaryContact.EmailAddress).NotEmpty().MinimumLength(3);
            RuleForEach(request => request.OtherContacts).ChildRules(contact =>
                contact.RuleFor(value => value.EmailAddress).NotEmpty());
        }
    }
}
