using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BankGateway.Database.Migrations;

/// <inheritdoc />
public partial class _20261222111051_AddLinking : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "gateway");

        migrationBuilder.CreateTable(
            name: "data_protection_keys",
            schema: "gateway",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                friendly_name = table.Column<string>(type: "text", nullable: true),
                xml = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_data_protection_keys", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "OpenIddictApplications",
            schema: "gateway",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                application_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                client_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                client_secret = table.Column<string>(type: "text", nullable: true),
                client_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                consent_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                display_name = table.Column<string>(type: "text", nullable: true),
                display_names = table.Column<string>(type: "text", nullable: true),
                json_web_key_set = table.Column<string>(type: "text", nullable: true),
                permissions = table.Column<string>(type: "text", nullable: true),
                post_logout_redirect_uris = table.Column<string>(type: "text", nullable: true),
                properties = table.Column<string>(type: "text", nullable: true),
                redirect_uris = table.Column<string>(type: "text", nullable: true),
                requirements = table.Column<string>(type: "text", nullable: true),
                settings = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_open_iddict_applications", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "OpenIddictScopes",
            schema: "gateway",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                description = table.Column<string>(type: "text", nullable: true),
                descriptions = table.Column<string>(type: "text", nullable: true),
                display_name = table.Column<string>(type: "text", nullable: true),
                display_names = table.Column<string>(type: "text", nullable: true),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                properties = table.Column<string>(type: "text", nullable: true),
                resources = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_open_iddict_scopes", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "OpenIddictAuthorizations",
            schema: "gateway",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                application_id = table.Column<Guid>(type: "uuid", nullable: true),
                concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                creation_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                properties = table.Column<string>(type: "text", nullable: true),
                scopes = table.Column<string>(type: "text", nullable: true),
                status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                subject = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_open_iddict_authorizations", x => x.id);
                table.ForeignKey(
                    name: "fk_open_iddict_authorizations_open_iddict_applications_application",
                    column: x => x.application_id,
                    principalSchema: "gateway",
                    principalTable: "OpenIddictApplications",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "OpenIddictTokens",
            schema: "gateway",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                application_id = table.Column<Guid>(type: "uuid", nullable: true),
                authorization_id = table.Column<Guid>(type: "uuid", nullable: true),
                concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                creation_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                expiration_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                payload = table.Column<string>(type: "text", nullable: true),
                properties = table.Column<string>(type: "text", nullable: true),
                redemption_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                reference_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                subject = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                type = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_open_iddict_tokens", x => x.id);
                table.ForeignKey(
                    name: "fk_open_iddict_tokens_open_iddict_applications_application_id",
                    column: x => x.application_id,
                    principalSchema: "gateway",
                    principalTable: "OpenIddictApplications",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "fk_open_iddict_tokens_open_iddict_authorizations_authorization_id",
                    column: x => x.authorization_id,
                    principalSchema: "gateway",
                    principalTable: "OpenIddictAuthorizations",
                    principalColumn: "id");
            });

        migrationBuilder.CreateIndex(
            name: "ix_open_iddict_applications_client_id",
            schema: "gateway",
            table: "OpenIddictApplications",
            column: "client_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_open_iddict_authorizations_application_id_status_subject_type",
            schema: "gateway",
            table: "OpenIddictAuthorizations",
            columns: new[] { "application_id", "status", "subject", "type" });

        migrationBuilder.CreateIndex(
            name: "ix_open_iddict_scopes_name",
            schema: "gateway",
            table: "OpenIddictScopes",
            column: "name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_open_iddict_tokens_application_id_status_subject_type",
            schema: "gateway",
            table: "OpenIddictTokens",
            columns: new[] { "application_id", "status", "subject", "type" });

        migrationBuilder.CreateIndex(
            name: "ix_open_iddict_tokens_authorization_id",
            schema: "gateway",
            table: "OpenIddictTokens",
            column: "authorization_id");

        migrationBuilder.CreateIndex(
            name: "ix_open_iddict_tokens_reference_id",
            schema: "gateway",
            table: "OpenIddictTokens",
            column: "reference_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "data_protection_keys",
            schema: "gateway");

        migrationBuilder.DropTable(
            name: "OpenIddictScopes",
            schema: "gateway");

        migrationBuilder.DropTable(
            name: "OpenIddictTokens",
            schema: "gateway");

        migrationBuilder.DropTable(
            name: "OpenIddictAuthorizations",
            schema: "gateway");

        migrationBuilder.DropTable(
            name: "OpenIddictApplications",
            schema: "gateway");
    }
}
