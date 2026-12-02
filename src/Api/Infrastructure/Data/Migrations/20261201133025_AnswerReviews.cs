using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PolishApp.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AnswerReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Replaced by answer_reviews; databases created before this migration still have it.
            migrationBuilder.Sql("DROP TABLE IF EXISTS claude_cache;");

            migrationBuilder.CreateTable(
                name: "answer_reviews",
                columns: table => new
                {
                    exercise_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    answer_key = table.Column<string>(type: "text", nullable: false),
                    answers = table.Column<List<string>>(type: "text[]", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    requests = table.Column<int>(type: "integer", nullable: false),
                    verdict = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    corrected = table.Column<string>(type: "text", nullable: true),
                    details = table.Column<string>(type: "text", nullable: true),
                    exercise_version = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    prompt_version = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_answer_reviews", x => new { x.exercise_id, x.answer_key });
                });

            migrationBuilder.CreateIndex(
                name: "IX_answer_reviews_status_requests",
                table: "answer_reviews",
                columns: new[] { "status", "requests" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "answer_reviews");
        }
    }
}
