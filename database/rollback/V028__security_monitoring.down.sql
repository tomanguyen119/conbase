-- Rollback of V028__security_monitoring.sql (run with the migration account). Incident records and their timeline are removed:
-- export them first (SELECT … FROM sec.SecurityIncident / sec.SecurityIncidentLog) if they must be kept for the record.
IF DATABASE_PRINCIPAL_ID(N'conbase_runtime') IS NOT NULL AND OBJECT_ID(N'sec.SecurityIncidentLog', N'U') IS NOT NULL
    REVOKE UPDATE, DELETE ON OBJECT::sec.SecurityIncidentLog FROM conbase_runtime;
IF OBJECT_ID(N'sec.SecurityIncidentLog', N'U') IS NOT NULL DROP TABLE sec.SecurityIncidentLog;
IF OBJECT_ID(N'sec.SecurityIncidentAlert', N'U') IS NOT NULL DROP TABLE sec.SecurityIncidentAlert;
IF OBJECT_ID(N'sec.SecurityIncident', N'U') IS NOT NULL DROP TABLE sec.SecurityIncident;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_LoginLog_UserTime' AND object_id = OBJECT_ID(N'core.LoginLog')) DROP INDEX IX_core_LoginLog_UserTime ON core.LoginLog;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_LoginLog_TenantIp' AND object_id = OBJECT_ID(N'core.LoginLog')) DROP INDEX IX_core_LoginLog_TenantIp ON core.LoginLog;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityEvent_TenantType' AND object_id = OBJECT_ID(N'sec.SecurityEvent')) DROP INDEX IX_sec_SecurityEvent_TenantType ON sec.SecurityEvent;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityAlert_AckBy' AND object_id = OBJECT_ID(N'sec.SecurityAlert')) DROP INDEX IX_sec_SecurityAlert_AckBy ON sec.SecurityAlert;
IF OBJECT_ID(N'sec.FK_sec_SecurityAlert_AckBy', N'F') IS NOT NULL ALTER TABLE sec.SecurityAlert DROP CONSTRAINT FK_sec_SecurityAlert_AckBy;
IF COL_LENGTH(N'sec.SecurityAlert', N'AcknowledgedAt') IS NOT NULL ALTER TABLE sec.SecurityAlert DROP COLUMN AcknowledgedAt;
IF COL_LENGTH(N'sec.SecurityAlert', N'AcknowledgedBy') IS NOT NULL ALTER TABLE sec.SecurityAlert DROP COLUMN AcknowledgedBy;
IF COL_LENGTH(N'sec.SecurityAlert', N'LastSeenAt') IS NOT NULL ALTER TABLE sec.SecurityAlert DROP COLUMN LastSeenAt;
IF OBJECT_ID(N'sec.DF_sec_SecurityAlert_Occurrences', N'D') IS NOT NULL ALTER TABLE sec.SecurityAlert DROP CONSTRAINT DF_sec_SecurityAlert_Occurrences;
IF COL_LENGTH(N'sec.SecurityAlert', N'Occurrences') IS NOT NULL ALTER TABLE sec.SecurityAlert DROP COLUMN Occurrences;
IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NOT NULL DELETE FROM dbo.SchemaVersion WHERE Version = 28;
