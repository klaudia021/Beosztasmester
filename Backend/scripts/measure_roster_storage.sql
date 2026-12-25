-- Short storage measurement for F7/D11 (snapshot vs diff).
-- Simulates an L-size instance (120 employees x 28 days x 4 shifts) stored as
-- 20 full snapshot versions. Worst case: every employee has one assignment on
-- every day, so 120 * 28 * 20 = 67,200 Assignment rows.
--
-- Run against a migrated database, e.g.:
--   docker compose exec -T postgres psql -U postgres -d mydatabase \
--     -v ON_ERROR_STOP=1 < Backend/scripts/measure_roster_storage.sql
--
-- The simulated assignments are loaded into a TEMP table cloned with the exact
-- schema and indexes of "Assignments" (LIKE ... INCLUDING ALL), so the script is
-- repeatable and does not bloat or modify the real table. Parent rows are
-- inserted inside a transaction that is rolled back.

BEGIN;

INSERT INTO "Department" ("Id", "Name")
VALUES ('00000000-0000-0000-0000-0000000000d1', 'Storage measurement unit');

INSERT INTO "Employees" (
    "Id", "DepartmentId", "Name", "Status", "ContractHoursPerWeek", "EntryDate")
SELECT
    md5('employee-' || employee_no)::uuid,
    '00000000-0000-0000-0000-0000000000d1',
    'Employee ' || employee_no,
    'ACTIVE',
    40,
    '2020-01-01T00:00:00Z'
FROM generate_series(1, 120) AS employee_no;

INSERT INTO "ShiftTypes" (
    "Id", "DepartmentId", "Code", "StartTime", "EndTime", "DurationMinutes", "IsNightShift")
VALUES
    (md5('shift-D')::uuid, '00000000-0000-0000-0000-0000000000d1', 'D', '06:00', '14:00', 480, false),
    (md5('shift-A')::uuid, '00000000-0000-0000-0000-0000000000d1', 'A', '14:00', '22:00', 480, false),
    (md5('shift-N')::uuid, '00000000-0000-0000-0000-0000000000d1', 'N', '22:00', '06:00', 480, true),
    (md5('shift-E')::uuid, '00000000-0000-0000-0000-0000000000d1', 'E', '08:00', '16:00', 480, false);

INSERT INTO "Horizons" ("Id", "DepartmentId", "StartDate", "EndDate", "Status")
VALUES (
    '00000000-0000-0000-0000-0000000000f1',
    '00000000-0000-0000-0000-0000000000d1',
    '2026-03-01T00:00:00Z',
    '2026-03-28T00:00:00Z',
    'ACTIVE');

INSERT INTO "RosterVersions" (
    "Id", "HorizonId", "VersionNumber", "Status", "CreatedBy", "CreatedDate", "Source")
SELECT
    md5('version-' || version_no)::uuid,
    '00000000-0000-0000-0000-0000000000f1',
    version_no,
    CASE WHEN version_no = 20 THEN 'PUBLISHED' ELSE 'ARCHIVED' END,
    'storage-measurement',
    now(),
    'solver'
FROM generate_series(1, 20) AS version_no;

CREATE TEMP TABLE "AssignmentsMeasure" (LIKE "Assignments" INCLUDING ALL) ON COMMIT DROP;

INSERT INTO "AssignmentsMeasure" (
    "Id", "RosterVersionId", "EmployeeId", "Date", "ShiftTypeId", "IsLocked", "Source")
SELECT
    md5('assignment-' || version_no || '-' || employee_no || '-' || day_no)::uuid,
    md5('version-' || version_no)::uuid,
    md5('employee-' || employee_no)::uuid,
    timestamp with time zone '2026-03-01 00:00:00+00' + (day_no - 1) * interval '1 day',
    md5('shift-' || (ARRAY['D', 'A', 'N', 'E'])[1 + ((employee_no + day_no) % 4)])::uuid,
    ((employee_no + day_no) % 17 = 0),
    'solver'
FROM generate_series(1, 20) AS version_no
CROSS JOIN generate_series(1, 120) AS employee_no
CROSS JOIN generate_series(1, 28) AS day_no;

ANALYZE "AssignmentsMeasure";

SELECT
    count(*) AS assignment_rows,
    count(DISTINCT "RosterVersionId") AS versions,
    pg_size_pretty(pg_table_size('"AssignmentsMeasure"')) AS table_heap_size,
    pg_size_pretty(pg_indexes_size('"AssignmentsMeasure"')) AS index_size,
    pg_size_pretty(pg_total_relation_size('"AssignmentsMeasure"')) AS total_table_size,
    round(pg_total_relation_size('"AssignmentsMeasure"')::numeric / count(*), 1) AS total_bytes_per_row
FROM "AssignmentsMeasure";

EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
SELECT *
FROM "AssignmentsMeasure"
WHERE "RosterVersionId" = md5('version-20')::uuid
  AND "DeletedAtUtc" IS NULL;

EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
SELECT *
FROM "AssignmentsMeasure"
WHERE "EmployeeId" = md5('employee-1')::uuid
  AND "Date" = '2026-03-01T00:00:00Z'
  AND "DeletedAtUtc" IS NULL;

EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
SELECT *
FROM "AssignmentsMeasure"
WHERE "RosterVersionId" = md5('version-20')::uuid
  AND "EmployeeId" = md5('employee-1')::uuid
  AND "Date" = '2026-03-01T00:00:00Z'
  AND "DeletedAtUtc" IS NULL;

ROLLBACK;
