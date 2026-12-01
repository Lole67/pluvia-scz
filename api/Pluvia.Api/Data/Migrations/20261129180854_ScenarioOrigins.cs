using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pluvia.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ScenarioOrigins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "scenario_origins",
                columns: table => new
                {
                    scenario_id = table.Column<string>(type: "TEXT", nullable: false),
                    source_id = table.Column<string>(type: "TEXT", nullable: false),
                    changes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scenario_origins", x => x.scenario_id);
                    table.ForeignKey(
                        name: "FK_scenario_origins_scenarios_scenario_id",
                        column: x => x.scenario_id,
                        principalTable: "scenarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_scenario_origins_scenarios_source_id",
                        column: x => x.source_id,
                        principalTable: "scenarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_scenario_origins_source_id",
                table: "scenario_origins",
                column: "source_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "scenario_origins");
        }
    }
}
