using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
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
    [InlineData("/contact", false)]
    [InlineData("/contact", true)]
    [InlineData("/wrapped-contact", false)]
    [InlineData("/wrapped-contact", true)]
    public async Task ValidationErrorsUseJsonPathsAndKeepCollectionIndexes(string path, bool customizeContract)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            if (customizeContract)
            {
                options.SerializerOptions.TypeInfoResolver = new DefaultJsonTypeInfoResolver
                {
                    Modifiers =
                    {
                        contract =>
                        {
                            if (contract.Type == typeof(ContactRequest))
                            {
                                contract.Properties.Single(property => property.Name == "primary_contact").Name = "main";
                            }
                        },
                    },
                };
            }
        });
        builder.Services.AddSingleton(new ContactRequest(new Contact("From DI"), []));
        builder.Services.AddScoped<IValidator<ContactRequest>>(_ => new ContactRequestValidator());

        await using WebApplication app = builder.Build();
        RouteGroupBuilder endpoints = app.MapGroup("");
        endpoints.AddRequestValidation();
        endpoints.MapPost("/contact", ([FromServices] ContactRequest _, [FromBody] ContactRequest request) => request);
        endpoints.MapPost("/wrapped-contact", ([AsParameters] ContactParameters parameters) => parameters.Body);
        await app.StartAsync();

        using HttpClient client = app.GetTestClient();
        string primaryContactName = customizeContract ? "main" : "primary_contact";
        using StringContent body = new(
            $$"""{"{{primaryContactName}}":{"email":""},"osoby":[{"email":"valid"},{"email":""}]}""",
            Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(new Uri(path, UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        ValidationProblemDetails? problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal(2, problem.Errors.Count);
        Assert.Equal(["Email is required.", "Email is too short."], problem.Errors[$"{primaryContactName}.email"]);
        Assert.Equal(["Email is required."], problem.Errors["osoby[1].email"]);
    }

    [Theory]
    [InlineData("/contact-array")]
    [InlineData("/contact-list")]
    public async Task ValidationErrorsUseJsonPathsForRootCollections(string path)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped<IValidator<Contact[]>>(_ => new ContactArrayValidator());
        builder.Services.AddScoped<IValidator<List<Contact>>>(_ => new ContactListValidator());

        await using WebApplication app = builder.Build();
        RouteGroupBuilder endpoints = app.MapGroup("");
        endpoints.AddRequestValidation();
        endpoints.MapPost("/contact-array", (Contact[] request, HttpContext context) =>
        {
            context.Response.Headers["X-Endpoint-Executed"] = "true";
            return request;
        });
        endpoints.MapPost("/contact-list", (List<Contact> request, HttpContext context) =>
        {
            context.Response.Headers["X-Endpoint-Executed"] = "true";
            return request;
        });
        await app.StartAsync();

        using HttpClient client = app.GetTestClient();
        using StringContent body = new("""[{"email":"valid"},{"email":""}]""", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(new Uri(path, UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("X-Endpoint-Executed"));

        ValidationProblemDetails? problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        KeyValuePair<string, string[]> error = Assert.Single(problem.Errors);
        Assert.Equal("[1].email", error.Key);
        Assert.Equal(["Email is required."], error.Value);
    }

    [Fact]
    public async Task ObjectRulesRunOnlyAfterAllFieldsOfThatObjectAreValid()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped<IValidator<PeriodRequest>>(_ => new PeriodRequestValidator());

        await using WebApplication app = builder.Build();
        RouteGroupBuilder endpoints = app.MapGroup("");
        endpoints.AddRequestValidation();
        endpoints.MapPost("/periods", (PeriodRequest request, HttpContext context) =>
        {
            context.Response.Headers["X-Endpoint-Executed"] = "true";
            return request;
        });
        await app.StartAsync();

        using HttpClient client = app.GetTestClient();
        Uri periodsUri = new("/periods", UriKind.Relative);
        using HttpResponseMessage invalidFields = await client.PostAsJsonAsync(periodsUri,
            new PeriodRequest(new Period(2025, 0), [new Period(2025, 2024)]));

        Assert.Equal(HttpStatusCode.BadRequest, invalidFields.StatusCode);
        Assert.False(invalidFields.Headers.Contains("X-Endpoint-Executed"));
        ValidationProblemDetails? fieldProblem = await invalidFields.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(fieldProblem);
        Assert.Equal(2, fieldProblem.Errors.Count);
        Assert.Equal(["End year is required."], fieldProblem.Errors["mainPeriod.endYear"]);
        Assert.Equal(["Period must be chronological."], fieldProblem.Errors["otherPeriods[0]"]);

        using HttpResponseMessage invalidOrder = await client.PostAsJsonAsync(periodsUri,
            new PeriodRequest(new Period(2025, 2024), [new Period(2024, 2025)]));

        Assert.Equal(HttpStatusCode.BadRequest, invalidOrder.StatusCode);
        Assert.False(invalidOrder.Headers.Contains("X-Endpoint-Executed"));
        ValidationProblemDetails? orderProblem = await invalidOrder.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(orderProblem);
        KeyValuePair<string, string[]> orderError = Assert.Single(orderProblem.Errors);
        Assert.Equal("mainPeriod", orderError.Key);
        Assert.Equal(["Period must be chronological."], orderError.Value);

        using HttpResponseMessage invalidElement = await client.PostAsJsonAsync(periodsUri,
            new PeriodRequest(new Period(2024, 2025), [new Period(2025, 0)]));

        Assert.Equal(HttpStatusCode.BadRequest, invalidElement.StatusCode);
        Assert.False(invalidElement.Headers.Contains("X-Endpoint-Executed"));
        ValidationProblemDetails? elementProblem = await invalidElement.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(elementProblem);
        KeyValuePair<string, string[]> elementError = Assert.Single(elementProblem.Errors);
        Assert.Equal("otherPeriods[0].endYear", elementError.Key);
        Assert.Equal(["End year is required."], elementError.Value);

        PeriodRequest validRequest = new(new Period(2024, 2025), [new Period(2024, 2025)]);
        using HttpResponseMessage valid = await client.PostAsJsonAsync(periodsUri, validRequest);

        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal("true", Assert.Single(valid.Headers.GetValues("X-Endpoint-Executed")));
        PeriodRequest? accepted = await valid.Content.ReadFromJsonAsync<PeriodRequest>();
        Assert.NotNull(accepted);
        Assert.Equal(validRequest.MainPeriod, accepted.MainPeriod);
        Assert.Equal(validRequest.OtherPeriods, accepted.OtherPeriods);
    }

    [SuppressMessage("Performance", "CA1812", Justification = "Created by Minimal APIs parameter binding.")]
    private sealed record ContactParameters([FromServices] ContactRequest Service, [FromBody] ContactRequest Body);

    [SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record ContactRequest(
        Contact PrimaryContact, [property: JsonPropertyName("osoby")] IReadOnlyList<Contact> OtherContacts);

    [SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record Contact([property: JsonPropertyName("email")] string EmailAddress);

    [SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record PeriodRequest(Period MainPeriod, Period[] OtherPeriods);

    [SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record Period(int StartYear, int EndYear);

    private sealed class PeriodRequestValidator : AbstractValidator<PeriodRequest>
    {
        public PeriodRequestValidator()
        {
            RuleFor(request => request.MainPeriod).SetValidator(new PeriodValidator());
            RuleForEach(request => request.OtherPeriods).SetValidator(new PeriodValidator());
        }
    }

    private sealed class PeriodValidator : AbstractValidator<Period>
    {
        public PeriodValidator()
        {
            RuleFor(period => period).SetValidator(new PeriodFieldsValidator()).DependentRules(() =>
                RuleFor(period => period).Must(period => period.StartYear <= period.EndYear)
                    .WithMessage("Period must be chronological."));
        }
    }

    private sealed class PeriodFieldsValidator : AbstractValidator<Period>
    {
        public PeriodFieldsValidator()
        {
            RuleFor(period => period.StartYear).GreaterThan(0).WithMessage("Start year is required.");
            RuleFor(period => period.EndYear).GreaterThan(0).WithMessage("End year is required.");
        }
    }

    private sealed class ContactArrayValidator : AbstractValidator<Contact[]>
    {
        public ContactArrayValidator()
        {
            RuleForEach(contacts => contacts).ChildRules(contact =>
                contact.RuleFor(value => value.EmailAddress).NotEmpty().WithMessage("Email is required."));
        }
    }

    private sealed class ContactListValidator : AbstractValidator<List<Contact>>
    {
        public ContactListValidator()
        {
            RuleForEach(contacts => contacts).ChildRules(contact =>
                contact.RuleFor(value => value.EmailAddress).NotEmpty().WithMessage("Email is required."));
        }
    }

    private sealed class ContactRequestValidator : AbstractValidator<ContactRequest>
    {
        public ContactRequestValidator()
        {
            RuleFor(request => request.PrimaryContact.EmailAddress)
                .NotEmpty().WithMessage("Email is required.")
                .MinimumLength(3).WithMessage("Email is too short.");
            RuleForEach(request => request.OtherContacts).ChildRules(contact =>
                contact.RuleFor(value => value.EmailAddress).NotEmpty().WithMessage("Email is required."));
        }
    }
}
