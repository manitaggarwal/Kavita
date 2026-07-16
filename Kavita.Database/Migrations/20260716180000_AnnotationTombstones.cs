using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kavita.Database.Migrations;

/// <inheritdoc />
public partial class AnnotationTombstones : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AppUserAnnotationTombstone",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                AnnotationId = table.Column<int>(type: "INTEGER", nullable: false),
                AppUserId = table.Column<int>(type: "INTEGER", nullable: false),
                DeletedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AppUserAnnotationTombstone", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AppUserAnnotationTombstone_AnnotationId",
            table: "AppUserAnnotationTombstone",
            column: "AnnotationId");

        migrationBuilder.CreateIndex(
            name: "IX_AppUserAnnotationTombstone_AppUserId_DeletedUtc",
            table: "AppUserAnnotationTombstone",
            columns: new[] { "AppUserId", "DeletedUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "AppUserAnnotationTombstone");
    }
}
