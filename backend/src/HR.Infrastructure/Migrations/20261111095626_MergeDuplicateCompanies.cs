using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HR.Infrastructure.Migrations
{
    /// <summary>
    /// Gộp các công ty trùng mã (seed SQL + seed EF từng chèn trùng: FPT x3, VNG x2...) về bản ghi có Id nhỏ nhất,
    /// chuyển mọi tham chiếu (tin, nhà tuyển dụng, chi nhánh, chiến dịch, gói dịch vụ, người theo dõi) sang bản gốc,
    /// rồi thêm unique index trên companies.code để không tái diễn.
    /// </summary>
    public partial class MergeDuplicateCompanies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
CREATE TEMPORARY TABLE tmp_company_merge AS
SELECT c.id AS dup_id, k.keep_id
FROM companies c
JOIN (SELECT code, MIN(id) AS keep_id FROM companies GROUP BY code HAVING COUNT(*) > 1) k ON k.code = c.code
WHERE c.id <> k.keep_id;");

            // Tài khoản recruiter do seeder tự sinh cho bản trùng (recruiter_<code>_<id>@hr.local) mà chưa đăng tin nào:
            // vô hiệu hóa (soft delete) thay vì gộp, để không chiếm hạn mức số tài khoản tuyển dụng của gói
            migrationBuilder.Sql(@"
UPDATE employers e
JOIN tmp_company_merge m ON e.company_id = m.dup_id
JOIN users u ON u.id = e.user_id
SET e.deleted_at = NOW(), u.is_active = 0
WHERE u.email LIKE 'recruiter\_%@hr.local'
  AND NOT EXISTS (SELECT 1 FROM jobs j WHERE j.employer_id = e.id);");

            foreach (var table in new[] { "jobs", "employers", "sites", "recruitment_campaigns", "company_subscriptions" })
            {
                migrationBuilder.Sql($@"
UPDATE `{table}` t JOIN tmp_company_merge m ON t.company_id = m.dup_id
SET t.company_id = m.keep_id;");
            }

            // candidate_follows có khóa chính (candidate_id, company_id): ai đã theo dõi cả 2 bản thì bỏ bản trùng
            migrationBuilder.Sql(@"
UPDATE IGNORE candidate_follows f JOIN tmp_company_merge m ON f.company_id = m.dup_id
SET f.company_id = m.keep_id;");
            migrationBuilder.Sql(@"
DELETE f FROM candidate_follows f JOIN tmp_company_merge m ON f.company_id = m.dup_id;");

            migrationBuilder.Sql(@"
DELETE c FROM companies c JOIN tmp_company_merge m ON c.id = m.dup_id;");
            migrationBuilder.Sql("DROP TEMPORARY TABLE tmp_company_merge;");

            migrationBuilder.CreateIndex(
                name: "uq_companies_code",
                table: "companies",
                column: "code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Chỉ gỡ index; không tách lại dữ liệu đã gộp.
            migrationBuilder.DropIndex(
                name: "uq_companies_code",
                table: "companies");
        }
    }
}
