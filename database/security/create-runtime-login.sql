-- Creates the two SQL logins CONBASE needs and maps the runtime one into the database. Run ONCE per environment by a DBA (sysadmin),
-- with sqlcmd variables so no password is stored in a file or in source control:
--   sqlcmd -S <server> -E -v DbName="Conbase" MigrationLogin="conbase_migrator" MigrationPassword="<from vault>" ^
--          RuntimeLogin="conbase_app" RuntimePassword="<from vault>" -i create-runtime-login.sql
-- Afterwards:
--   Database:MigrationConnectionString → MigrationLogin (deployment pipeline / --migrate only)
--   Database:ConnectionString          → RuntimeLogin  (application), Database:RuntimeUser = RuntimeLogin, Database:AutoMigrate = false
-- Neither login is sysadmin. The migration login is db_owner of this database only; the runtime login only gets conbase_runtime (V027).
-- Prefer Windows/Entra ID authentication where available (replace FROM LOGIN / WITH PASSWORD accordingly).
:on error exit
SET NOCOUNT ON;
IF SUSER_ID(N'$(MigrationLogin)') IS NULL
    CREATE LOGIN [$(MigrationLogin)] WITH PASSWORD = N'$(MigrationPassword)', CHECK_POLICY = ON, DEFAULT_DATABASE = [$(DbName)];
IF SUSER_ID(N'$(RuntimeLogin)') IS NULL
    CREATE LOGIN [$(RuntimeLogin)] WITH PASSWORD = N'$(RuntimePassword)', CHECK_POLICY = ON, DEFAULT_DATABASE = [$(DbName)];
GO
USE [$(DbName)];
GO
IF DATABASE_PRINCIPAL_ID(N'$(MigrationLogin)') IS NULL CREATE USER [$(MigrationLogin)] FOR LOGIN [$(MigrationLogin)];
ALTER ROLE db_owner ADD MEMBER [$(MigrationLogin)];
IF DATABASE_PRINCIPAL_ID(N'$(RuntimeLogin)') IS NULL CREATE USER [$(RuntimeLogin)] FOR LOGIN [$(RuntimeLogin)];
-- conbase_runtime exists once migration V027 has run; the application also adds Database:RuntimeUser to it after migrating
IF DATABASE_PRINCIPAL_ID(N'conbase_runtime') IS NOT NULL ALTER ROLE conbase_runtime ADD MEMBER [$(RuntimeLogin)];
GO
-- verification: the runtime login must not be privileged
SELECT p.name, IS_SRVROLEMEMBER('sysadmin', p.name) AS IsSysadmin,
       (SELECT COUNT(*) FROM sys.database_role_members rm JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
        WHERE rm.member_principal_id = DATABASE_PRINCIPAL_ID(N'$(RuntimeLogin)') AND r.name = N'db_owner') AS IsDbOwner
FROM sys.server_principals p WHERE p.name = N'$(RuntimeLogin)';
