using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HR.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CandidateContactUnlocksAndCompanyOwners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "candidate_contact_unlocks",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    company_id = table.Column<int>(type: "int", nullable: false),
                    candidate_id = table.Column<int>(type: "int", nullable: false),
                    unlocked_by_user_id = table.Column<int>(type: "int", nullable: false),
                    unlocked_at = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_candidate_contact_unlocks", x => x.id);
                    table.ForeignKey(
                        name: "fk_candidate_contact_unlocks_candidates_candidate_id",
                        column: x => x.candidate_id,
                        principalTable: "candidates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_candidate_contact_unlocks_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_candidate_contact_unlocks_candidate_id",
                table: "candidate_contact_unlocks",
                column: "candidate_id");

            migrationBuilder.CreateIndex(
                name: "ix_candidate_contact_unlocks_company_id_candidate_id",
                table: "candidate_contact_unlocks",
                columns: new[] { "company_id", "candidate_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_candidate_contact_unlocks_company_id_unlocked_at",
                table: "candidate_contact_unlocks",
                columns: new[] { "company_id", "unlocked_at" });

            // Dữ liệu cũ: mọi NTD đều là RECRUITER nên không ai quản lý được đội tuyển dụng.
            // Công ty chưa có OWNER/HR_MANAGER thì nâng NTD đăng ký sớm nhất lên OWNER.
            migrationBuilder.Sql(@"
UPDATE employers e
JOIN (
    SELECT company_id, MIN(id) AS first_id FROM employers
    WHERE company_id IS NOT NULL AND deleted_at IS NULL
    GROUP BY company_id
    HAVING SUM(role_in_company IN ('OWNER','HR_MANAGER')) = 0
) f ON f.first_id = e.id
SET e.role_in_company = 'OWNER';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "candidate_contact_unlocks");
        }
    }
}
