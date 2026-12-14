-- Least privilege for the application at run time (finding CFG-2).
-- Two accounts, two jobs:
--   * migration account (deployment only): owns the schema – runs database/migrations (DDL). db_owner of this database, never sysadmin.
--   * runtime account (the web application): member of the role below – read/write data and execute, NO DDL, NO user/permission
--     management, cannot change the migration history and cannot rewrite or delete the audit trail.
-- The role is defined here so it evolves with the schema; database-scope grants also cover schemas added by later migrations.
-- The login and its password are created by the DBA (database/security/create-runtime-login.sql) – never in a migration.
-- Rollback: database/rollback/V027__runtime_least_privilege.down.sql
IF DATABASE_PRINCIPAL_ID(N'conbase_runtime') IS NULL CREATE ROLE conbase_runtime AUTHORIZATION dbo;
GO
GRANT SELECT, INSERT, UPDATE, DELETE, EXECUTE TO conbase_runtime;
-- reports run under EXECUTE AS USER = 'conbase_report_reader' (SELECT on reporting views only); the runtime may only switch to it
GRANT IMPERSONATE ON USER::conbase_report_reader TO conbase_runtime;
-- migration history belongs to the migration account
DENY INSERT, UPDATE, DELETE ON OBJECT::dbo.SchemaVersion TO conbase_runtime;
-- audit trail and security event stream are append-only for the application
DENY UPDATE, DELETE ON OBJECT::core.AuditLog TO conbase_runtime;
DENY UPDATE, DELETE ON OBJECT::core.LoginLog TO conbase_runtime;
DENY UPDATE, DELETE ON OBJECT::sec.SecurityEvent TO conbase_runtime;
