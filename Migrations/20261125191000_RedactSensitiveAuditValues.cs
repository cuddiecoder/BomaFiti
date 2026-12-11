using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BomaFiti.Migrations
{
    /// <inheritdoc />
    public partial class RedactSensitiveAuditValues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $audit_redaction$
                DECLARE
                    audit_row RECORD;
                    details JSONB;
                    cleaned JSONB;
                BEGIN
                    FOR audit_row IN
                        SELECT "Id", "ChangesJson"
                        FROM "CompanyAuditLogs"
                        WHERE "ChangesJson" IS NOT NULL
                    LOOP
                        BEGIN
                            details := audit_row."ChangesJson"::jsonb;
                            IF jsonb_typeof(details) = 'array' THEN
                                SELECT COALESCE(
                                    jsonb_agg(
                                        CASE
                                            WHEN jsonb_typeof(item) = 'object'
                                                AND lower(COALESCE(item ->> 'field', item ->> 'Field', ''))
                                                    ~ '(email|phone|national.?id|emergencycontact|address|message|body|content|notes|paymentinstructions|password|secret|token|hash|connectionstring|privatekey|apikey|credential|securitystamp|recoverycode|authenticator)'
                                            THEN jsonb_build_object(
                                                'field', COALESCE(item ->> 'field', item ->> 'Field'),
                                                'note', 'value hidden')
                                            WHEN jsonb_typeof(item) = 'object'
                                            THEN item - 'Changed' - 'changed'
                                            ELSE item
                                        END ORDER BY ordinal),
                                    '[]'::jsonb)
                                INTO cleaned
                                FROM jsonb_array_elements(details) WITH ORDINALITY AS fields(item, ordinal);

                                UPDATE "CompanyAuditLogs"
                                SET "ChangesJson" = cleaned::text
                                WHERE "Id" = audit_row."Id";
                            ELSE
                                UPDATE "CompanyAuditLogs"
                                SET "ChangesJson" = '[{"note":"Legacy audit details hidden during privacy cleanup."}]'
                                WHERE "Id" = audit_row."Id";
                            END IF;
                        EXCEPTION WHEN OTHERS THEN
                            UPDATE "CompanyAuditLogs"
                            SET "ChangesJson" = '[{"note":"Legacy audit details hidden during privacy cleanup."}]'
                            WHERE "Id" = audit_row."Id";
                        END;
                    END LOOP;

                    UPDATE "CompanyAuditLogs" AS logs
                    SET "ActorName" = split_part(trim(users."FullName"), ' ', 1)
                    FROM "AspNetUsers" AS users
                    WHERE logs."ActorUserId" = users."Id"
                      AND NULLIF(trim(users."FullName"), '') IS NOT NULL;
                END;
                $audit_redaction$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
