using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MdmBilling.Migrations
{
    /// <inheritdoc />
    public partial class AddRunBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RunBatch",
                columns: table => new
                {
                    RunId = table.Column<int>(type: "int", nullable: false),
                    BatchId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RunBatch", x => new { x.RunId, x.BatchId });
                    table.ForeignKey(
                        name: "FK_RunBatch_BatchProcessingRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "BatchProcessingRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RunBatch_BillingBatches_BatchId",
                        column: x => x.BatchId,
                        principalTable: "BillingBatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RunBatch_BatchId",
                table: "RunBatch",
                column: "BatchId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RunBatch");
        }
    }
}
