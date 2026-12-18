-- Rollback V090 (Watermark Management).
-- REFUSES to run (THROW 50090, nothing changed) once any tenant saved a watermark policy or uploaded a watermark logo: dropping them would lose
-- the tenant's configuration and the policy versions referenced by the export audit log. The system-defaults row written by V090 itself is not
-- tenant data. When it runs: drops sec.WatermarkRule, sec.WatermarkTemplate, sec.WatermarkPolicyVersion, sec.WatermarkPolicy, sec.WatermarkAsset.
-- Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 90; redeploy the application version before V090
-- (or keep the application and register the pass-through NoWatermarkService – every export is then unwatermarked again).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @used int = 0;
IF OBJECT_ID(N'sec.WatermarkPolicy', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = (SELECT COUNT(*) FROM sec.WatermarkPolicy WHERE TenantId IS NOT NULL)
        + (SELECT COUNT(*) FROM sec.WatermarkPolicyVersion WHERE TenantId IS NOT NULL)
        + (SELECT COUNT(*) FROM sec.WatermarkAsset)', N'@n int OUTPUT', @n = @used OUTPUT;
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V090 rollback stopped: ', @used, N' watermark record(s) of tenants exist (policies, policy versions, logos). Nothing was changed.');
    THROW 50090, @msg, 1;
END
GO
DROP TABLE IF EXISTS sec.WatermarkRule;
DROP TABLE IF EXISTS sec.WatermarkTemplate;
DROP TABLE IF EXISTS sec.WatermarkPolicyVersion;
DROP TABLE IF EXISTS sec.WatermarkPolicy;
DROP TABLE IF EXISTS sec.WatermarkAsset;
GO
