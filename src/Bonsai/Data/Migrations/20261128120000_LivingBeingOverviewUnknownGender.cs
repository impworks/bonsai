using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bonsai.Data.Migrations
{
    /// <summary>
    /// Data-only migration: earlier versions cached an unknown gender (no Bio.Gender.IsMale fact) as false (female).
    /// Resets such overviews to null (unknown). Rows with an explicit IsMale value are not touched.
    /// </summary>
    public partial class LivingBeingOverviewUnknownGender : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            if (migrationBuilder.IsNpgsql())
            {
                // row by row with an exception handler: facts that cannot be parsed as JSON are left as they are
                migrationBuilder.Sql(@"
                    DO $$
                    DECLARE r RECORD;
                    BEGIN
                        FOR r IN
                            SELECT o.""PageId"", p.""Facts""
                            FROM ""LivingBeingOverviews"" AS o
                            INNER JOIN ""Pages"" AS p ON p.""Id"" = o.""PageId""
                            WHERE o.""Gender"" = false
                        LOOP
                            BEGIN
                                IF (r.""Facts""::json #>> '{Bio.Gender,IsMale}') IS NULL THEN
                                    UPDATE ""LivingBeingOverviews"" SET ""Gender"" = NULL WHERE ""PageId"" = r.""PageId"";
                                END IF;
                            EXCEPTION WHEN others THEN
                                NULL;
                            END;
                        END LOOP;
                    END $$;
                ");
            }
            else if (migrationBuilder.IsSqlite())
            {
                // facts that are not valid JSON are left as they are
                migrationBuilder.Sql(@"
                    UPDATE ""LivingBeingOverviews""
                    SET ""Gender"" = NULL
                    WHERE ""Gender"" = 0
                      AND ""PageId"" IN (
                          SELECT ""Id""
                          FROM ""Pages""
                          WHERE CASE
                                    WHEN json_valid(""Facts"") THEN json_extract(""Facts"", '$.""Bio.Gender"".IsMale') IS NULL
                                    ELSE 0
                                END
                      );
                ");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // nothing to revert: null is the correct value for an unknown gender
        }
    }
}
