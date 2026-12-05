using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ModeloBackEndAPI.Infrastructure;

#nullable disable

namespace ModeloBackEndAPI.Migrations;

[DbContext(typeof(Contexto))]
[Migration("20261204120000_ProtegeAcesso")]
public sealed class ProtegeAcesso : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("TitularId", "Contas", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<string>("NomeCompleto", "Contas", type: "text", nullable: true);

        migrationBuilder.AddColumn<Guid>("PublicId", "Usuarios", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<Guid>("SessionId", "Usuarios", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<string>("EmailNormalizado", "Usuarios", type: "character varying(254)", maxLength: 254, nullable: true);

        migrationBuilder.Sql("""
            UPDATE "Usuarios"
            SET "PublicId" = gen_random_uuid(),
                "SessionId" = gen_random_uuid(),
                "EmailNormalizado" = upper(trim("Email"));
            """);

        migrationBuilder.AlterColumn<Guid>("PublicId", "Usuarios", type: "uuid", nullable: false,
            oldClrType: typeof(Guid), oldType: "uuid", oldNullable: true);
        migrationBuilder.AlterColumn<Guid>("SessionId", "Usuarios", type: "uuid", nullable: false,
            oldClrType: typeof(Guid), oldType: "uuid", oldNullable: true);
        migrationBuilder.AlterColumn<string>("EmailNormalizado", "Usuarios", type: "character varying(254)", maxLength: 254, nullable: false,
            oldClrType: typeof(string), oldType: "character varying(254)", oldMaxLength: 254, oldNullable: true);

        foreach (var coluna in new[] { "Agencia", "Numero" })
        {
            migrationBuilder.AlterColumn<string>(coluna, "Contas", type: "character varying(20)", maxLength: 20, nullable: false,
                oldClrType: typeof(string), oldType: "text");
        }

        migrationBuilder.CreateIndex("IX_Contas_Agencia_Numero", "Contas", new[] { "Agencia", "Numero" }, unique: true);
        migrationBuilder.CreateIndex("IX_Usuarios_EmailNormalizado", "Usuarios", "EmailNormalizado", unique: true);
        migrationBuilder.CreateIndex("IX_Usuarios_PublicId", "Usuarios", "PublicId", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_Contas_Agencia_Numero", "Contas");
        migrationBuilder.DropIndex("IX_Usuarios_EmailNormalizado", "Usuarios");
        migrationBuilder.DropIndex("IX_Usuarios_PublicId", "Usuarios");
        migrationBuilder.DropColumn("TitularId", "Contas");
        migrationBuilder.DropColumn("NomeCompleto", "Contas");
        migrationBuilder.DropColumn("PublicId", "Usuarios");
        migrationBuilder.DropColumn("SessionId", "Usuarios");
        migrationBuilder.DropColumn("EmailNormalizado", "Usuarios");

        foreach (var coluna in new[] { "Agencia", "Numero" })
        {
            migrationBuilder.AlterColumn<string>(coluna, "Contas", type: "text", nullable: false,
                oldClrType: typeof(string), oldType: "character varying(20)", oldMaxLength: 20);
        }
    }

    protected override void BuildTargetModel(Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder) =>
        ModeloProtegeAcesso.Configurar(modelBuilder);
}
