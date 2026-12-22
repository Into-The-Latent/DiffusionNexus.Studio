using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiffusionNexus.Studio.Data.Store.Migrations
{
    /// <inheritdoc />
    public partial class AddGalleryChecksAndMarks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GalleryChecks",
                table: "LegacyImports",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "GalleryChecks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PathKey = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    FilePath = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    FileSize = table.Column<long>(type: "INTEGER", nullable: false),
                    FileLastWriteUtcTicks = table.Column<long>(type: "INTEGER", nullable: false),
                    RatingLabel = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    RatingScore = table.Column<double>(type: "REAL", nullable: false),
                    CheckedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GalleryChecks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GalleryMarks",
                columns: table => new
                {
                    PathKey = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    FilePath = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    IsNsfw = table.Column<bool>(type: "INTEGER", nullable: false),
                    MarkedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GalleryMarks", x => x.PathKey);
                });

            migrationBuilder.CreateTable(
                name: "GalleryTags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GalleryTags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GalleryCheckTags",
                columns: table => new
                {
                    CheckId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false),
                    Confidence = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GalleryCheckTags", x => new { x.CheckId, x.TagId });
                    table.ForeignKey(
                        name: "FK_GalleryCheckTags_GalleryChecks_CheckId",
                        column: x => x.CheckId,
                        principalTable: "GalleryChecks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GalleryCheckTags_GalleryTags_TagId",
                        column: x => x.TagId,
                        principalTable: "GalleryTags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GalleryChecks_PathKey",
                table: "GalleryChecks",
                column: "PathKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GalleryCheckTags_TagId",
                table: "GalleryCheckTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_GalleryTags_Name",
                table: "GalleryTags",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GalleryCheckTags");

            migrationBuilder.DropTable(
                name: "GalleryMarks");

            migrationBuilder.DropTable(
                name: "GalleryChecks");

            migrationBuilder.DropTable(
                name: "GalleryTags");

            migrationBuilder.DropColumn(
                name: "GalleryChecks",
                table: "LegacyImports");
        }
    }
}
