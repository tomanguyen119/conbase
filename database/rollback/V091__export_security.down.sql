-- Rollback V091 (Export Security Pipeline – export control / DLP / export audit).
-- REFUSES to run (THROW 50091, nothing changed) once classification rules, export policies, policy history, export approval requests or export
-- audit rows exist: dropping them would lose the tenant's security configuration and the evidence of who exported what.
-- When it runs: drops sec.ExportAuditLog, sec.ExportApprovalRequest, sec.ExportPolicyChange, sec.ExportPolicy, sec.DocumentClassificationRule and
-- the column sec.UserSession.StepUpMethod. Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 91 and redeploy the
-- application version before V091 (its DI registers the pass-through pipeline again).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @used int = 0;
IF OBJECT_ID(N'sec.ExportAuditLog', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = (SELECT COUNT(*) FROM sec.ExportAuditLog) + (SELECT COUNT(*) FROM sec.ExportApprovalRequest)
        + (SELECT COUNT(*) FROM sec.ExportPolicyChange) + (SELECT COUNT(*) FROM sec.ExportPolicy) + (SELECT COUNT(*) FROM sec.DocumentClassificationRule)',
        N'@n int OUTPUT', @n = @used OUTPUT;
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V091 rollback stopped: ', @used,
        N' export security record(s) exist (export audit log, approval requests, policies, policy history, classification rules). Nothing was changed.');
    THROW 50091, @msg, 1;
END
GO
IF OBJECT_ID(N'sec.ExportAuditLog', N'U') IS NOT NULL DROP TABLE sec.ExportAuditLog;
IF OBJECT_ID(N'sec.ExportApprovalRequest', N'U') IS NOT NULL DROP TABLE sec.ExportApprovalRequest;
IF OBJECT_ID(N'sec.ExportPolicyChange', N'U') IS NOT NULL DROP TABLE sec.ExportPolicyChange;
IF OBJECT_ID(N'sec.ExportPolicy', N'U') IS NOT NULL DROP TABLE sec.ExportPolicy;
IF OBJECT_ID(N'sec.DocumentClassificationRule', N'U') IS NOT NULL DROP TABLE sec.DocumentClassificationRule;
GO
IF COL_LENGTH(N'sec.UserSession', N'StepUpMethod') IS NOT NULL ALTER TABLE sec.UserSession DROP COLUMN StepUpMethod;
GO
