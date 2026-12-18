-- Rollback V083: drops core.TenantHost. Lost: the link → enterprise mappings (re-insert them after re-applying V083).
-- The application before V083 asks for the enterprise code at sign-in again. Back up first; run as the migration login;
-- then DELETE dbo.SchemaVersion WHERE Version = 83; redeploy the application version before V083.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'core.TenantHost', N'U') IS NOT NULL DROP TABLE core.TenantHost;
GO
