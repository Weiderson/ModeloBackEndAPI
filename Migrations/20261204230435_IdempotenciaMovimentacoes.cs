using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ModeloBackEndAPI.Migrations
{
    /// <inheritdoc />
    public partial class IdempotenciaMovimentacoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IdempotenciasTransacao",
                columns: table => new
                {
                    TitularId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChaveHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PedidoHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdempotenciasTransacao", x => new { x.TitularId, x.ChaveHash });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IdempotenciasTransacao");
        }
    }
}
