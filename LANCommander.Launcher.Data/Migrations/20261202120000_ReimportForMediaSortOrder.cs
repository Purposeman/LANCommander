using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LANCommander.Launcher.Data.Migrations
{
    /// <summary>
    /// Media used to be imported without its sort order, so every screenshot and video has order 0.
    /// Marking games and media as never imported makes the next import fetch them again, this time
    /// with the order set on the server.
    /// </summary>
    public partial class ReimportForMediaSortOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE Games SET ImportedOn = '0001-01-01 00:00:00'");
            migrationBuilder.Sql("UPDATE Media SET ImportedOn = '0001-01-01 00:00:00'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
