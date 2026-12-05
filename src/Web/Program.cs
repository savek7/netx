using System.Reflection;
using Scalar.AspNetCore;
using Tools.Http.Validation;
using Tools.Logging;
using Tools.Mediation.MediatR;
using Web;

var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
{
    Args = args,
    EnvironmentName = Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider" ? "Development" : null,
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
});

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddLogging(builder.Logging, builder.Configuration);
builder.Services.AddMediation();

var modules = HostModules.Create(builder.Environment);
modules.RegisterServices(builder.Services);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapGet("/", () =>
{
    return "OK";
}); 

RouteGroupBuilder moduleEndpoints = app.MapGroup("");
moduleEndpoints.AddRequestValidation();
modules.MapEndpoints(moduleEndpoints, app.Environment);

await app.RunAsync();
