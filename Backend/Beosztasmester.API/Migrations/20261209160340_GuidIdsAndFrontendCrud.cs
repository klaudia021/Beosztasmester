using Microsoft.EntityFrameworkCore.Migrations;

namespace Beosztasmester.Migrations;

public partial class GuidIdsAndFrontendCrud : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TEMP TABLE "__GuidMigrationMap"
            (
                "TableName" text NOT NULL,
                "OldId" integer NOT NULL,
                "NewId" uuid NOT NULL,
                PRIMARY KEY ("TableName", "OldId")
            ) ON COMMIT DROP;

            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Assignments', "Id", gen_random_uuid() FROM "Assignments";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'AuditEntries', "Id", gen_random_uuid() FROM "AuditEntries";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Competencies', "Id", gen_random_uuid() FROM "Competencies";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'DemandTemplates', "Id", gen_random_uuid() FROM "DemandTemplates";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Demands', "Id", gen_random_uuid() FROM "Demands";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Department', "Id", gen_random_uuid() FROM "Department";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Employees', "Id", gen_random_uuid() FROM "Employees";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'EmployeeCompetencies', "Id", gen_random_uuid() FROM "EmployeeCompetencies";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Horizons', "Id", gen_random_uuid() FROM "Horizons";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Requests', "Id", gen_random_uuid() FROM "Requests";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'RosterVersions', "Id", gen_random_uuid() FROM "RosterVersions";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Rules', "Id", gen_random_uuid() FROM "Rules";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'ShiftTypes', "Id", gen_random_uuid() FROM "ShiftTypes";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'SolverRuns', "Id", gen_random_uuid() FROM "SolverRuns";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'Unavailabilities', "Id", gen_random_uuid() FROM "Unavailabilities";
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT 'UserIds', "UserId", gen_random_uuid() FROM "AuditEntries"
            ON CONFLICT ("TableName", "OldId") DO NOTHING;
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT DISTINCT 'RuleScopeRefs', "ScopeRefId", gen_random_uuid()
            FROM "Rules" WHERE "ScopeRefId" IS NOT NULL
            ON CONFLICT ("TableName", "OldId") DO NOTHING;
            INSERT INTO "__GuidMigrationMap" ("TableName", "OldId", "NewId")
            SELECT DISTINCT 'AuditEntity:' || "Entity", "EntityId", gen_random_uuid()
            FROM "AuditEntries"
            ON CONFLICT ("TableName", "OldId") DO NOTHING;

            DO $$
            DECLARE item record;
            BEGIN
                FOR item IN
                    SELECT * FROM (VALUES
                        ('Assignments'), ('AuditEntries'), ('Competencies'), ('DemandTemplates'),
                        ('Demands'), ('Department'), ('Employees'), ('EmployeeCompetencies'),
                        ('Horizons'), ('Requests'), ('RosterVersions'), ('Rules'), ('ShiftTypes'),
                        ('SolverRuns'), ('Unavailabilities')
                    ) AS tables(table_name)
                LOOP
                    EXECUTE format('ALTER TABLE %I ADD COLUMN "Id_Guid" uuid', item.table_name);
                    EXECUTE format(
                        'UPDATE %I AS target SET "Id_Guid" = mapping."NewId" FROM "__GuidMigrationMap" AS mapping WHERE mapping."TableName" = %L AND mapping."OldId" = target."Id"',
                        item.table_name, item.table_name);
                END LOOP;

                FOR item IN
                    SELECT * FROM (VALUES
                        ('Assignments', 'EmployeeId', 'Employees'),
                        ('Assignments', 'RosterVersionId', 'RosterVersions'),
                        ('Assignments', 'ShiftTypeId', 'ShiftTypes'),
                        ('Demands', 'CompetencyId', 'Competencies'),
                        ('Demands', 'DepartmentId', 'Department'),
                        ('Demands', 'ShiftTypeId', 'ShiftTypes'),
                        ('DemandTemplates', 'CompetencyId', 'Competencies'),
                        ('DemandTemplates', 'DepartmentId', 'Department'),
                        ('DemandTemplates', 'ShiftTypeId', 'ShiftTypes'),
                        ('Department', 'ParentId', 'Department'),
                        ('Employees', 'DepartmentId', 'Department'),
                        ('EmployeeCompetencies', 'CompetencyId', 'Competencies'),
                        ('EmployeeCompetencies', 'EmployeeId', 'Employees'),
                        ('Horizons', 'DepartmentId', 'Department'),
                        ('Requests', 'EmployeeId', 'Employees'),
                        ('Requests', 'ShiftTypeId', 'ShiftTypes'),
                        ('RosterVersions', 'HorizonId', 'Horizons'),
                        ('Rules', 'DepartmentId', 'Department'),
                        ('ShiftTypes', 'DepartmentId', 'Department'),
                        ('SolverRuns', 'HorizonId', 'Horizons'),
                        ('Unavailabilities', 'EmployeeId', 'Employees')
                    ) AS columns(table_name, column_name, target_table)
                LOOP
                    EXECUTE format(
                        'ALTER TABLE %I ADD COLUMN %I uuid',
                        item.table_name, item.column_name || '_Guid');
                    EXECUTE format(
                        'UPDATE %I AS target SET %I = mapping."NewId" FROM "__GuidMigrationMap" AS mapping WHERE mapping."TableName" = %L AND mapping."OldId" = target.%I',
                        item.table_name, item.column_name || '_Guid', item.target_table, item.column_name);
                END LOOP;

                ALTER TABLE "AuditEntries" ADD COLUMN "EntityId_Guid" uuid;
                UPDATE "AuditEntries" AS audit
                SET "EntityId_Guid" = mapping."NewId"
                FROM "__GuidMigrationMap" AS mapping
                WHERE mapping."OldId" = audit."EntityId"
                  AND mapping."TableName" = CASE audit."Entity"
                      WHEN 'Employee' THEN 'Employees'
                      WHEN 'Department' THEN 'Department'
                      WHEN 'Competency' THEN 'Competencies'
                      WHEN 'ShiftType' THEN 'ShiftTypes'
                      WHEN 'Horizon' THEN 'Horizons'
                      WHEN 'RosterVersion' THEN 'RosterVersions'
                      ELSE 'AuditEntity:' || audit."Entity"
                  END;

                ALTER TABLE "AuditEntries" ADD COLUMN "UserId_Guid" uuid;
                UPDATE "AuditEntries" AS audit
                SET "UserId_Guid" = mapping."NewId"
                FROM "__GuidMigrationMap" AS mapping
                WHERE mapping."TableName" = 'UserIds' AND mapping."OldId" = audit."UserId";

                ALTER TABLE "Rules" ADD COLUMN "ScopeRefId_Guid" uuid;
                UPDATE "Rules" AS rule
                SET "ScopeRefId_Guid" = mapping."NewId"
                FROM "__GuidMigrationMap" AS mapping
                WHERE mapping."OldId" = rule."ScopeRefId"
                  AND mapping."TableName" = CASE rule."Scope"
                      WHEN 'Employee' THEN 'Employees'
                      WHEN 'Department' THEN 'Department'
                      WHEN 'OrgUnit' THEN 'Department'
                      WHEN 'Competency' THEN 'Competencies'
                      WHEN 'ShiftType' THEN 'ShiftTypes'
                      ELSE 'RuleScopeRefs'
                  END;
            END $$;

            DO $$
            DECLARE item record;
            BEGIN
                FOR item IN
                    SELECT constraint_record.conname, relation.relname, namespace.nspname,
                           constraint_record.contype
                    FROM pg_constraint AS constraint_record
                    JOIN pg_class AS relation ON relation.oid = constraint_record.conrelid
                    JOIN pg_namespace AS namespace ON namespace.oid = relation.relnamespace
                    WHERE namespace.nspname = current_schema()
                      AND relation.relname = ANY (ARRAY[
                          'Assignments', 'AuditEntries', 'Competencies', 'DemandTemplates',
                          'Demands', 'Department', 'Employees', 'EmployeeCompetencies',
                          'Horizons', 'Requests', 'RosterVersions', 'Rules', 'ShiftTypes',
                          'SolverRuns', 'Unavailabilities'
                      ])
                      AND constraint_record.contype IN ('f', 'p')
                    ORDER BY CASE constraint_record.contype WHEN 'f' THEN 0 ELSE 1 END
                LOOP
                    EXECUTE format('ALTER TABLE %I.%I DROP CONSTRAINT %I',
                        item.nspname, item.relname, item.conname);
                END LOOP;

                FOR item IN
                    SELECT * FROM (VALUES
                        ('Assignments', 'Id'), ('Assignments', 'EmployeeId'),
                        ('Assignments', 'RosterVersionId'), ('Assignments', 'ShiftTypeId'),
                        ('AuditEntries', 'Id'), ('AuditEntries', 'EntityId'), ('AuditEntries', 'UserId'),
                        ('Competencies', 'Id'),
                        ('DemandTemplates', 'Id'), ('DemandTemplates', 'CompetencyId'),
                        ('DemandTemplates', 'DepartmentId'), ('DemandTemplates', 'ShiftTypeId'),
                        ('Demands', 'Id'), ('Demands', 'CompetencyId'), ('Demands', 'DepartmentId'),
                        ('Demands', 'ShiftTypeId'),
                        ('Department', 'Id'), ('Department', 'ParentId'),
                        ('Employees', 'Id'), ('Employees', 'DepartmentId'),
                        ('EmployeeCompetencies', 'Id'), ('EmployeeCompetencies', 'CompetencyId'),
                        ('EmployeeCompetencies', 'EmployeeId'),
                        ('Horizons', 'Id'), ('Horizons', 'DepartmentId'),
                        ('Requests', 'Id'), ('Requests', 'EmployeeId'), ('Requests', 'ShiftTypeId'),
                        ('RosterVersions', 'Id'), ('RosterVersions', 'HorizonId'),
                        ('Rules', 'Id'), ('Rules', 'DepartmentId'), ('Rules', 'ScopeRefId'),
                        ('ShiftTypes', 'Id'), ('ShiftTypes', 'DepartmentId'),
                        ('SolverRuns', 'Id'), ('SolverRuns', 'HorizonId'),
                        ('Unavailabilities', 'Id'), ('Unavailabilities', 'EmployeeId')
                    ) AS columns(table_name, column_name)
                LOOP
                    EXECUTE format('ALTER TABLE %I DROP COLUMN %I',
                        item.table_name, item.column_name);
                    EXECUTE format('ALTER TABLE %I RENAME COLUMN %I TO %I',
                        item.table_name, item.column_name || '_Guid', item.column_name);
                END LOOP;

                FOR item IN
                    SELECT * FROM (VALUES
                        ('Assignments'), ('AuditEntries'), ('Competencies'), ('DemandTemplates'),
                        ('Demands'), ('Department'), ('Employees'), ('EmployeeCompetencies'),
                        ('Horizons'), ('Requests'), ('RosterVersions'), ('Rules'), ('ShiftTypes'),
                        ('SolverRuns'), ('Unavailabilities')
                    ) AS tables(table_name)
                LOOP
                    EXECUTE format('ALTER TABLE %I ALTER COLUMN "Id" SET NOT NULL', item.table_name);
                    EXECUTE format('ALTER TABLE %I ALTER COLUMN "Id" SET DEFAULT gen_random_uuid()', item.table_name);
                    EXECUTE format('ALTER TABLE %I ADD CONSTRAINT %I PRIMARY KEY ("Id")',
                        item.table_name, 'PK_' || item.table_name);
                END LOOP;
            END $$;

            ALTER TABLE "Assignments"
                ADD CONSTRAINT "FK_Assignments_Employees_EmployeeId" FOREIGN KEY ("EmployeeId") REFERENCES "Employees" ("Id") ON DELETE CASCADE,
                ADD CONSTRAINT "FK_Assignments_RosterVersions_RosterVersionId" FOREIGN KEY ("RosterVersionId") REFERENCES "RosterVersions" ("Id") ON DELETE CASCADE,
                ADD CONSTRAINT "FK_Assignments_ShiftTypes_ShiftTypeId" FOREIGN KEY ("ShiftTypeId") REFERENCES "ShiftTypes" ("Id") ON DELETE CASCADE;
            ALTER TABLE "Demands"
                ADD CONSTRAINT "FK_Demands_Competencies_CompetencyId" FOREIGN KEY ("CompetencyId") REFERENCES "Competencies" ("Id"),
                ADD CONSTRAINT "FK_Demands_Department_DepartmentId" FOREIGN KEY ("DepartmentId") REFERENCES "Department" ("Id") ON DELETE CASCADE,
                ADD CONSTRAINT "FK_Demands_ShiftTypes_ShiftTypeId" FOREIGN KEY ("ShiftTypeId") REFERENCES "ShiftTypes" ("Id") ON DELETE CASCADE;
            ALTER TABLE "DemandTemplates"
                ADD CONSTRAINT "FK_DemandTemplates_Competencies_CompetencyId" FOREIGN KEY ("CompetencyId") REFERENCES "Competencies" ("Id"),
                ADD CONSTRAINT "FK_DemandTemplates_Department_DepartmentId" FOREIGN KEY ("DepartmentId") REFERENCES "Department" ("Id") ON DELETE CASCADE,
                ADD CONSTRAINT "FK_DemandTemplates_ShiftTypes_ShiftTypeId" FOREIGN KEY ("ShiftTypeId") REFERENCES "ShiftTypes" ("Id") ON DELETE CASCADE;
            ALTER TABLE "Department"
                ADD CONSTRAINT "FK_Department_Department_ParentId" FOREIGN KEY ("ParentId") REFERENCES "Department" ("Id");
            ALTER TABLE "Employees"
                ADD CONSTRAINT "FK_Employees_Department_DepartmentId" FOREIGN KEY ("DepartmentId") REFERENCES "Department" ("Id") ON DELETE CASCADE;
            ALTER TABLE "EmployeeCompetencies"
                ADD CONSTRAINT "FK_EmployeeCompetencies_Competencies_CompetencyId" FOREIGN KEY ("CompetencyId") REFERENCES "Competencies" ("Id") ON DELETE CASCADE,
                ADD CONSTRAINT "FK_EmployeeCompetencies_Employees_EmployeeId" FOREIGN KEY ("EmployeeId") REFERENCES "Employees" ("Id") ON DELETE CASCADE;
            ALTER TABLE "Horizons"
                ADD CONSTRAINT "FK_Horizons_Department_DepartmentId" FOREIGN KEY ("DepartmentId") REFERENCES "Department" ("Id") ON DELETE CASCADE;
            ALTER TABLE "Requests"
                ADD CONSTRAINT "FK_Requests_Employees_EmployeeId" FOREIGN KEY ("EmployeeId") REFERENCES "Employees" ("Id") ON DELETE CASCADE,
                ADD CONSTRAINT "FK_Requests_ShiftTypes_ShiftTypeId" FOREIGN KEY ("ShiftTypeId") REFERENCES "ShiftTypes" ("Id");
            ALTER TABLE "RosterVersions"
                ADD CONSTRAINT "FK_RosterVersions_Horizons_HorizonId" FOREIGN KEY ("HorizonId") REFERENCES "Horizons" ("Id") ON DELETE CASCADE;
            ALTER TABLE "Rules"
                ADD CONSTRAINT "FK_Rules_Department_DepartmentId" FOREIGN KEY ("DepartmentId") REFERENCES "Department" ("Id") ON DELETE CASCADE;
            ALTER TABLE "ShiftTypes"
                ADD CONSTRAINT "FK_ShiftTypes_Department_DepartmentId" FOREIGN KEY ("DepartmentId") REFERENCES "Department" ("Id") ON DELETE CASCADE;
            ALTER TABLE "Unavailabilities"
                ADD CONSTRAINT "FK_Unavailabilities_Employees_EmployeeId" FOREIGN KEY ("EmployeeId") REFERENCES "Employees" ("Id") ON DELETE CASCADE;

            CREATE INDEX "IX_Assignments_EmployeeId" ON "Assignments" ("EmployeeId");
            CREATE INDEX "IX_Assignments_RosterVersionId" ON "Assignments" ("RosterVersionId");
            CREATE INDEX "IX_Assignments_ShiftTypeId" ON "Assignments" ("ShiftTypeId");
            CREATE INDEX "IX_Demands_CompetencyId" ON "Demands" ("CompetencyId");
            CREATE INDEX "IX_Demands_DepartmentId" ON "Demands" ("DepartmentId");
            CREATE INDEX "IX_Demands_ShiftTypeId" ON "Demands" ("ShiftTypeId");
            CREATE INDEX "IX_DemandTemplates_CompetencyId" ON "DemandTemplates" ("CompetencyId");
            CREATE INDEX "IX_DemandTemplates_DepartmentId" ON "DemandTemplates" ("DepartmentId");
            CREATE INDEX "IX_DemandTemplates_ShiftTypeId" ON "DemandTemplates" ("ShiftTypeId");
            CREATE INDEX "IX_Department_ParentId" ON "Department" ("ParentId");
            CREATE INDEX "IX_Employees_DepartmentId" ON "Employees" ("DepartmentId");
            CREATE INDEX "IX_EmployeeCompetencies_CompetencyId" ON "EmployeeCompetencies" ("CompetencyId");
            CREATE INDEX "IX_EmployeeCompetencies_EmployeeId" ON "EmployeeCompetencies" ("EmployeeId");
            CREATE INDEX "IX_Horizons_DepartmentId" ON "Horizons" ("DepartmentId");
            CREATE INDEX "IX_Requests_EmployeeId" ON "Requests" ("EmployeeId");
            CREATE INDEX "IX_Requests_ShiftTypeId" ON "Requests" ("ShiftTypeId");
            CREATE INDEX "IX_RosterVersions_HorizonId" ON "RosterVersions" ("HorizonId");
            CREATE INDEX "IX_Rules_DepartmentId" ON "Rules" ("DepartmentId");
            CREATE INDEX "IX_ShiftTypes_DepartmentId" ON "ShiftTypes" ("DepartmentId");
            CREATE INDEX "IX_Unavailabilities_EmployeeId" ON "Unavailabilities" ("EmployeeId");
            CREATE UNIQUE INDEX "IX_Competencies_Code" ON "Competencies" ("Code");
            """
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("GUID migration rollback is not supported because generated GUIDs cannot be losslessly converted to integer IDs.");
}
