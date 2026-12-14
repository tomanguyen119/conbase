-- Rollback of V027__runtime_least_privilege.sql. Run with the migration account, after pointing the application back at an account
-- that does not depend on the role (otherwise the application loses its data access).
-- Removes members first (logins themselves are not touched), then the role and the migration record.
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER ROLE conbase_runtime DROP MEMBER ' + QUOTENAME(m.name) + N';' + CHAR(10)
FROM sys.database_role_members rm
JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id AND r.name = N'conbase_runtime'
JOIN sys.database_principals m ON m.principal_id = rm.member_principal_id;
EXEC sys.sp_executesql @sql;
IF DATABASE_PRINCIPAL_ID(N'conbase_runtime') IS NOT NULL DROP ROLE conbase_runtime;  -- dropping the role removes its grants and denies
IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NOT NULL DELETE FROM dbo.SchemaVersion WHERE Version = 27;
