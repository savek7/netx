using Tools.Mediation.MediatR;
using FluentValidation;
using Modules.Defaults.Application;
using Modules.Defaults.Infrastructure;
using Modules.Defaults.Presentation;
using Modules.Defaults.PublicApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Tools.Modularity;
using Tools.Persistence;

namespace Modules.Defaults;

public static class DefaultModule
{
    public static IModule Create() => new DefaultModuleImplementation();
}

internal sealed class DefaultModuleImplementation : IModule
{
    public string Id => "Default";
    public IReadOnlyCollection<string> RequiredDependencies => Array.Empty<string>();

    public void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddDbContext<DefaultDbContext>((provider, options) =>
        {
            string connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException("ConnectionStrings:Default is required.");
            options.UseNpgsql(connectionString).AddInterceptors(new PublicIdSaveChangesInterceptor());
        });
        services.AddScoped<IExampleRepository, ExampleRepository>();
        services.AddCommandHandler<CreateExample, CreateExampleHandler, ExampleRecord>();
        services.AddQueryHandler<GetExampleById, GetExampleByIdHandler, ExampleRecord>();
        services.AddScoped<IExampleApi, ExampleApi>();
        services.AddValidatorsFromAssemblyContaining<DefaultModuleImplementation>(includeInternalTypes: true);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(environment);
        if (environment.IsDevelopment())
        {
            ExampleEndpoints.Map(endpoints);
        }
    }
}
