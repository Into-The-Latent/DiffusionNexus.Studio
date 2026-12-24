using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiffusionNexus.Studio.Data.Store.Migrations
{
    /// <inheritdoc />
    public partial class AddGalleryCheckIsStill : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsStill",
                table: "GalleryChecks",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsStill",
                table: "GalleryChecks");
        }
    }
}
