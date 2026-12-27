using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Modules.Defaults.Domain;
using Modules.Defaults.Infrastructure;
using Modules.Defaults.PublicApi;
using Npgsql;
using Testcontainers.PostgreSql;
using Tools.Persistence;
using Tools.Results;
using Xunit;

namespace Modules.Defaults.IntegrationTests;

public sealed class PostgresTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder().WithImage("postgres:17").Build();

    public Task InitializeAsync() => postgres.StartAsync();
    public async Task DisposeAsync() => await postgres.DisposeAsync();

    [Fact]
    public async Task MigrationsAndBothInterfacesPersistAcrossHostRestart()
    {
        string connectionString = postgres.GetConnectionString();
        Guid httpId;
        Guid apiId;

        await using (TestFactory factory = new(connectionString))
        {
            using HttpClient client = factory.CreateClient();
            // Starting the host must not apply migrations.
            await using (NpgsqlConnection connection = new(connectionString))
            {
                await connection.OpenAsync();
                await using NpgsqlCommand command = new("SELECT to_regclass('default.\"Examples\"')::text", connection);
                Assert.Equal(DBNull.Value, await command.ExecuteScalarAsync());
            }

            await RunMigration(connectionString);

            await using (NpgsqlConnection connection = new(connectionString))
            {
                await connection.OpenAsync();
                await using NpgsqlCommand command = new("SELECT count(*) FROM \"default\".\"Migrations\"", connection);
                Assert.Equal(2L, await command.ExecuteScalarAsync());
            }

            using HttpResponseMessage response = await client.PostAsJsonAsync("/default/examples", new { Name = "From HTTP" });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            HttpExample? created = await response.Content.ReadFromJsonAsync<HttpExample>();
            Assert.NotNull(created);
            httpId = created.Id;
            Assert.Equal(4, httpId.Version);
            Assert.NotNull(response.Headers.Location);
            Assert.Equal($"/default/examples/{httpId}", response.Headers.Location.OriginalString);
            Assert.Equal(created, await client.GetFromJsonAsync<HttpExample>(response.Headers.Location));

            using IServiceScope scope = factory.Services.CreateScope();
            IExampleApi api = scope.ServiceProvider.GetRequiredService<IExampleApi>();
            Assert.Equal(created.Name, (await api.FindByIdAsync(httpId)).Value.Name);
            apiId = (await api.CreateAsync("From API")).Value.Id;
            Assert.Equal(4, apiId.Version);
            Assert.NotEqual(httpId, apiId);
            Assert.Equal("From API", (await client.GetFromJsonAsync<HttpExample>($"/default/examples/{apiId}"))?.Name);

            using HttpResponseMessage invalid = await client.PostAsJsonAsync("/default/examples", new { Name = "  " });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal(ErrorCategory.Validation, Assert.Single((await api.CreateAsync("  ")).Errors).Category);
        }

        await using (TestFactory restarted = new(connectionString))
        {
            using HttpClient client = restarted.CreateClient();
            Assert.Equal("From HTTP", (await client.GetFromJsonAsync<HttpExample>($"/default/examples/{httpId}"))?.Name);
            Assert.Equal("From API", (await client.GetFromJsonAsync<HttpExample>($"/default/examples/{apiId}"))?.Name);
            using IServiceScope scope = restarted.Services.CreateScope();
            IExampleApi api = scope.ServiceProvider.GetRequiredService<IExampleApi>();
            Assert.Equal("From API", (await api.FindByIdAsync(apiId)).Value.Name);
            Assert.Equal("From HTTP", (await api.FindByIdAsync(httpId)).Value.Name);
        }
    }

    [Fact]
    public void SynchronousSaveGeneratesPublicIdAndTechnicalKey()
    {
        DbContextOptions<DefaultDbContext> options = new DbContextOptionsBuilder<DefaultDbContext>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new PublicIdSaveChangesInterceptor())
            .Options;
        using DefaultDbContext context = new(options);
        context.Database.EnsureCreated();

        Example example = new("Generated synchronously");
        context.Examples.Add(example);

        Assert.Equal(1, context.SaveChanges());

        Assert.Equal(4, example.PublicId.Version);
        Assert.True(example.Id > 0);
    }

    [Fact]
    public async Task SavesGenerateOrPreservePublicIdsAndRejectDuplicatesAndChanges()
    {
        string connectionString = postgres.GetConnectionString();
        await RunMigration(connectionString);
        await using TestFactory factory = new(connectionString);
        Example generated = new("Generated");
        Guid importedId = Guid.Parse("96be735f-b272-491b-99c8-cdf8b7bebe45");
        Example imported = new("Imported") { PublicId = importedId };

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            DefaultDbContext context = scope.ServiceProvider.GetRequiredService<DefaultDbContext>();
            context.Examples.AddRange(generated, imported);

            Assert.Equal(2, await context.SaveChangesAsync());

            Assert.Equal(4, generated.PublicId.Version);
            Assert.True(generated.Id > 0);
            Assert.True(imported.Id > 0);
            Assert.NotEqual(generated.Id, imported.Id);
            Assert.Equal(importedId, imported.PublicId);

            context.Examples.Add(new Example("Duplicate") { PublicId = importedId });
            DbUpdateException duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(duplicate.InnerException).SqlState);
        }

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            DefaultDbContext context = scope.ServiceProvider.GetRequiredService<DefaultDbContext>();
            Example saved = await context.Examples.SingleAsync(example => example.Id == imported.Id);
            Assert.Equal(importedId, saved.PublicId);
            saved.PublicId = Guid.NewGuid();

            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());

            await context.Entry(saved).ReloadAsync();
            Assert.Equal(importedId, saved.PublicId);
        }
    }

    [Fact]
    public async Task PublicIdsAreOptionalForEntitiesWithCompositeKeys()
    {
        DbContextOptions<CompositeKeyContext> options = new DbContextOptionsBuilder<CompositeKeyContext>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new PublicIdSaveChangesInterceptor())
            .Options;
        CompositeKeyWithPublicId first = new(7, 11);
        CompositeKeyWithPublicId second = new(7, 13);
        CompositeKeyWithoutPublicId privateRecord = new(7, 11);

        await using (CompositeKeyContext context = new(options))
        {
            await context.Database.EnsureCreatedAsync();
            context.AddRange(first, second, privateRecord);
            Assert.Equal(3, await context.SaveChangesAsync());
        }

        Assert.Equal(4, first.PublicId.Version);
        Assert.Equal(4, second.PublicId.Version);
        Assert.NotEqual(first.PublicId, second.PublicId);

        await using (CompositeKeyContext updateContext = new(options))
        {
            updateContext.Update(first with { Name = "Updated" });

            Assert.Equal(1, await updateContext.SaveChangesAsync());
        }

        await using (CompositeKeyContext updateContext = new(options))
        {
            updateContext.Update(first with { PublicId = Guid.NewGuid() });

            await Assert.ThrowsAsync<InvalidOperationException>(() => updateContext.SaveChangesAsync());
        }

        await using CompositeKeyContext readContext = new(options);
        CompositeKeyWithPublicId? updated = await readContext.FindAsync<CompositeKeyWithPublicId>(7, 11);
        Assert.NotNull(updated);
        Assert.Equal("Updated", updated.Name);
        Assert.Equal(first.PublicId, updated.PublicId);
        Assert.Equal(second.PublicId, (await readContext.FindAsync<CompositeKeyWithPublicId>(7, 13))?.PublicId);
        Assert.NotNull(await readContext.FindAsync<CompositeKeyWithoutPublicId>(7, 11));
    }

    [Fact]
    public async Task MigrationPreservesExistingRecordsAndSupportsPreviousHostFormat()
    {
        string connectionString = postgres.GetConnectionString();
        Guid existingId = Guid.NewGuid();
        Guid previousHostId = Guid.NewGuid();
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using (NpgsqlCommand previousSchema = new("""
            CREATE SCHEMA "default";
            CREATE TABLE "default"."Examples" (
                "Id" uuid NOT NULL CONSTRAINT "PK_Examples" PRIMARY KEY,
                "Name" text NOT NULL
            );
            CREATE TABLE "default"."Migrations" (
                "Version" bigint NOT NULL CONSTRAINT "UC_Version" UNIQUE,
                "AppliedOn" timestamp,
                "Description" varchar(1024)
            );
            INSERT INTO "default"."Migrations" ("Version", "AppliedOn", "Description")
            VALUES (20261103204529, TIMESTAMP '2026-11-03 20:45:29', 'InitialDefault');
            INSERT INTO "default"."Examples" ("Id", "Name") VALUES (@id, 'Existing');
            """, connection))
        {
            previousSchema.Parameters.AddWithValue("id", existingId);
            await previousSchema.ExecuteNonQueryAsync();
        }

        await RunMigration(connectionString);

        await using (NpgsqlCommand previousHostRead = new("""
            SELECT "Name" FROM "default"."Examples" WHERE "Id" = @id
            """, connection))
        {
            previousHostRead.Parameters.AddWithValue("id", existingId);
            Assert.Equal("Existing", await previousHostRead.ExecuteScalarAsync());
        }

        await using (NpgsqlCommand previousHostWrite = new("""
            INSERT INTO "default"."Examples" ("Id", "Name") VALUES (@id, 'From previous host')
            """, connection))
        {
            previousHostWrite.Parameters.AddWithValue("id", previousHostId);
            Assert.Equal(1, await previousHostWrite.ExecuteNonQueryAsync());
        }

        await using TestFactory factory = new(connectionString);
        using HttpClient client = factory.CreateClient();
        using IServiceScope scope = factory.Services.CreateScope();
        IExampleApi api = scope.ServiceProvider.GetRequiredService<IExampleApi>();
        DefaultDbContext context = scope.ServiceProvider.GetRequiredService<DefaultDbContext>();
        Assert.Equal(new HttpExample(existingId, "Existing"), await client.GetFromJsonAsync<HttpExample>($"/default/examples/{existingId}"));
        Assert.Equal(new ExampleRecord(previousHostId, "From previous host"), (await api.FindByIdAsync(previousHostId)).Value);
        Assert.True((await context.Examples.SingleAsync(example => example.PublicId == existingId)).Id > 0);
        Assert.True((await context.Examples.SingleAsync(example => example.PublicId == previousHostId)).Id > 0);

        ExampleRecord created = (await api.CreateAsync("From current host")).Value;
        await using NpgsqlCommand readCurrentRecord = new("""
            SELECT "Name" FROM "default"."Examples" WHERE "Id" = @id
            """, connection);
        readCurrentRecord.Parameters.AddWithValue("id", created.Id);
        Assert.Equal(created.Name, await readCurrentRecord.ExecuteScalarAsync());
    }

    [Fact]
    public async Task RunningMigrationAgainPreservesAppliedMigrationHistory()
    {
        string connectionString = postgres.GetConnectionString();
        await RunMigration(connectionString);
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync();
        (long Version, DateTime AppliedOn)[] history = await ReadMigrationHistory(connection);
        Assert.Equal([20261103204529L, 20261222210000L], history.Select(migration => migration.Version));

        await RunMigration(connectionString);

        Assert.Equal(history, await ReadMigrationHistory(connection));
    }

    private static async Task<(long Version, DateTime AppliedOn)[]> ReadMigrationHistory(NpgsqlConnection connection)
    {
        await using NpgsqlCommand command = new("""
            SELECT "Version", "AppliedOn" FROM "default"."Migrations" ORDER BY "Version"
            """, connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        List<(long Version, DateTime AppliedOn)> history = [];
        while (await reader.ReadAsync())
        {
            history.Add((reader.GetInt64(0), reader.GetDateTime(1)));
        }

        return [.. history];
    }

    private static async Task RunMigration(string connectionString)
    {
        using Process migration = new();
        migration.StartInfo.FileName = "dotnet";
        migration.StartInfo.ArgumentList.Add("run");
        migration.StartInfo.ArgumentList.Add("--disable-build-servers");
        migration.StartInfo.ArgumentList.Add("--project");
        migration.StartInfo.ArgumentList.Add(Path.GetFullPath("../../../../../src/Migrations/Migrations.csproj", AppContext.BaseDirectory));
        migration.StartInfo.ArgumentList.Add("--");
        migration.StartInfo.ArgumentList.Add("Default");
        migration.StartInfo.Environment["ConnectionStrings__Default"] = connectionString;
        migration.StartInfo.RedirectStandardOutput = true;
        migration.StartInfo.RedirectStandardError = true;
        migration.Start();
        Task<string> output = migration.StandardOutput.ReadToEndAsync();
        Task<string> error = migration.StandardError.ReadToEndAsync();
        await migration.WaitForExitAsync();
        Assert.True(migration.ExitCode == 0, $"{await output}\n{await error}");
    }

    private sealed class TestFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = connectionString,
            }));
        }
    }

    private sealed class CompositeKeyContext(DbContextOptions<CompositeKeyContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<CompositeKeyWithPublicId>().HasKey(entity => new { entity.GroupId, entity.MemberId });
            modelBuilder.Entity<CompositeKeyWithoutPublicId>().HasKey(entity => new { entity.GroupId, entity.MemberId });
        }
    }

    private sealed record CompositeKeyWithPublicId(int GroupId, int MemberId) : IHasPublicId
    {
        public Guid PublicId { get; set; }
        public string Name { get; init; } = "Original";
    }

    private sealed record CompositeKeyWithoutPublicId(int GroupId, int MemberId);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Created by JSON deserialization.")]
    private sealed record HttpExample(Guid Id, string Name);
}
