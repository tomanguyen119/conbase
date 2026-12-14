-- Rollback of V026__security_identity.sql. Drops ONLY the sec.* objects created by V026; core tables (users, refresh tokens, login log) are
-- untouched, so password sign-in keeps working on the previous application version.
-- Effect: every MFA enrolment, passkey, recovery code, device, session record, QR request, security event and alert is lost; users sign in
-- with their password again. Take a backup first (see docs/12-security.md – Backup & Recovery) and run inside a maintenance window:
--   1. stop the application  2. run this script  3. deploy the previous application version  4. start the application.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'sec.SecurityAlert', N'U') IS NOT NULL DROP TABLE sec.SecurityAlert;
IF OBJECT_ID(N'sec.SecurityEvent', N'U') IS NOT NULL DROP TABLE sec.SecurityEvent;
IF OBJECT_ID(N'sec.QrLoginSession', N'U') IS NOT NULL DROP TABLE sec.QrLoginSession;
IF OBJECT_ID(N'sec.AuthChallenge', N'U') IS NOT NULL DROP TABLE sec.AuthChallenge;
IF OBJECT_ID(N'sec.Passkey', N'U') IS NOT NULL DROP TABLE sec.Passkey;
IF OBJECT_ID(N'sec.RecoveryCode', N'U') IS NOT NULL DROP TABLE sec.RecoveryCode;
IF OBJECT_ID(N'sec.UserMfa', N'U') IS NOT NULL DROP TABLE sec.UserMfa;
IF OBJECT_ID(N'sec.UserSession', N'U') IS NOT NULL DROP TABLE sec.UserSession;
IF OBJECT_ID(N'sec.UserDevice', N'U') IS NOT NULL DROP TABLE sec.UserDevice;
IF OBJECT_ID(N'sec.TenantPolicy', N'U') IS NOT NULL DROP TABLE sec.TenantPolicy;
IF SCHEMA_ID(N'sec') IS NOT NULL EXEC(N'DROP SCHEMA [sec]');
IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NOT NULL DELETE FROM dbo.SchemaVersion WHERE Version = 26;
-- permissions sec.* are re-synchronised from code at start-up; remove them only when going back to a version without them:
DELETE rp FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId WHERE p.PermissionCode LIKE N'sec.%';
DELETE FROM core.Permission WHERE PermissionCode LIKE N'sec.%';
COMMIT;
