using FluentMigrator;
using FluentMigrator.Postgres;

namespace Modules.Defaults.Infrastructure.Migrations;

[Migration(20261222210000)]
internal sealed class SeparateExampleIdentifiers : Migration
{
    public override void Up()
    {
        Alter.Table("Examples").InSchema("default")
            .AddColumn("TechnicalId").AsInt64().NotNullable().Identity(PostgresGenerationType.Always);
        Delete.PrimaryKey("PK_Examples").FromTable("Examples").InSchema("default");
        Create.PrimaryKey("PK_Examples").OnTable("Examples").WithSchema("default").Column("TechnicalId");
        Create.UniqueConstraint("UQ_Examples_PublicId").OnTable("Examples").WithSchema("default").Column("Id");
    }

    public override void Down()
    {
        Delete.UniqueConstraint("UQ_Examples_PublicId").FromTable("Examples").InSchema("default");
        Delete.PrimaryKey("PK_Examples").FromTable("Examples").InSchema("default");
        Create.PrimaryKey("PK_Examples").OnTable("Examples").WithSchema("default").Column("Id");
        Delete.Column("TechnicalId").FromTable("Examples").InSchema("default");
    }
}
