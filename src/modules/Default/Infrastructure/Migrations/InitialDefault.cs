using FluentMigrator;
using FluentMigrator.Postgres;

namespace Modules.Defaults.Infrastructure.Migrations;

[Migration(20261103204529)]
internal sealed class InitialDefault : Migration
{
    public override void Up()
    {
        Create.Table("Examples").InSchema("default")
            .WithColumn("Id").AsInt64().NotNullable().PrimaryKey("PK_Examples").Identity(PostgresGenerationType.Always)
            .WithColumn("PublicId").AsGuid().NotNullable().Unique("UQ_Examples_PublicId")
            .WithColumn("Name").AsCustom("text").NotNullable();
    }

    public override void Down() => Delete.Table("Examples").InSchema("default");
}
