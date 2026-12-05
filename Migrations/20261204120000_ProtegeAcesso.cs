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
        migrationBuilder.AddColumn<Guid>("TitularId", "Contas", type: "uniqueidentifier", nullable: true);
        migrationBuilder.AddColumn<string>("NomeCompleto", "Contas", type: "nvarchar(max)", nullable: true);

        migrationBuilder.AddColumn<Guid>("PublicId", "Usuarios", type: "uniqueidentifier", nullable: true);
        migrationBuilder.AddColumn<Guid>("SessionId", "Usuarios", type: "uniqueidentifier", nullable: true);
        migrationBuilder.AddColumn<string>("EmailNormalizado", "Usuarios", type: "nvarchar(254)", maxLength: 254, nullable: true);

        // Adia a compilação do UPDATE até as colunas existirem também no script idempotente.
        migrationBuilder.Sql("""
            EXEC(N'UPDATE [Usuarios]
                SET [PublicId] = NEWID(), [SessionId] = NEWID(), [EmailNormalizado] = UPPER(TRIM([Email]))');
            """);

        migrationBuilder.AlterColumn<Guid>("PublicId", "Usuarios", type: "uniqueidentifier", nullable: false,
            oldClrType: typeof(Guid), oldType: "uniqueidentifier", oldNullable: true);
        migrationBuilder.AlterColumn<Guid>("SessionId", "Usuarios", type: "uniqueidentifier", nullable: false,
            oldClrType: typeof(Guid), oldType: "uniqueidentifier", oldNullable: true);
        migrationBuilder.AlterColumn<string>("EmailNormalizado", "Usuarios", type: "nvarchar(254)", maxLength: 254, nullable: false,
            oldClrType: typeof(string), oldType: "nvarchar(254)", oldMaxLength: 254, oldNullable: true);

        foreach (var coluna in new[] { "Agencia", "Numero" })
        {
            migrationBuilder.AlterColumn<string>(coluna, "Contas", type: "nvarchar(20)", maxLength: 20, nullable: false,
                oldClrType: typeof(string), oldType: "nvarchar(max)");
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
            migrationBuilder.AlterColumn<string>(coluna, "Contas", type: "nvarchar(max)", nullable: false,
                oldClrType: typeof(string), oldType: "nvarchar(20)", oldMaxLength: 20);
        }
    }

    protected override void BuildTargetModel(Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder) =>
        ModeloProtegeAcesso.Configurar(modelBuilder);
}
