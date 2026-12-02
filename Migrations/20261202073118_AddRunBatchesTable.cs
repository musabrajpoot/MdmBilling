using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MdmBilling.Migrations
{
    /// <inheritdoc />
    public partial class AddRunBatchesTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RunBatch_BatchProcessingRuns_RunId",
                table: "RunBatch");

            migrationBuilder.DropForeignKey(
                name: "FK_RunBatch_BillingBatches_BatchId",
                table: "RunBatch");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RunBatch",
                table: "RunBatch");

            migrationBuilder.RenameTable(
                name: "RunBatch",
                newName: "RunBatches");

            migrationBuilder.RenameIndex(
                name: "IX_RunBatch_BatchId",
                table: "RunBatches",
                newName: "IX_RunBatches_BatchId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RunBatches",
                table: "RunBatches",
                columns: new[] { "RunId", "BatchId" });

            migrationBuilder.AddForeignKey(
                name: "FK_RunBatches_BatchProcessingRuns_RunId",
                table: "RunBatches",
                column: "RunId",
                principalTable: "BatchProcessingRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RunBatches_BillingBatches_BatchId",
                table: "RunBatches",
                column: "BatchId",
                principalTable: "BillingBatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RunBatches_BatchProcessingRuns_RunId",
                table: "RunBatches");

            migrationBuilder.DropForeignKey(
                name: "FK_RunBatches_BillingBatches_BatchId",
                table: "RunBatches");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RunBatches",
                table: "RunBatches");

            migrationBuilder.RenameTable(
                name: "RunBatches",
                newName: "RunBatch");

            migrationBuilder.RenameIndex(
                name: "IX_RunBatches_BatchId",
                table: "RunBatch",
                newName: "IX_RunBatch_BatchId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RunBatch",
                table: "RunBatch",
                columns: new[] { "RunId", "BatchId" });

            migrationBuilder.AddForeignKey(
                name: "FK_RunBatch_BatchProcessingRuns_RunId",
                table: "RunBatch",
                column: "RunId",
                principalTable: "BatchProcessingRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RunBatch_BillingBatches_BatchId",
                table: "RunBatch",
                column: "BatchId",
                principalTable: "BillingBatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
