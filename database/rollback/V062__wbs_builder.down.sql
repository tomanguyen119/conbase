-- Rollback V062: drops the WBS template and baseline tables and the NodeType / Status / Description columns of prj.WbsItem.
-- Data kept: every WBS item (code, name, parent, dates, weight, progress) and every document using it. Data lost: WBS templates, WBS baselines, node
-- types, descriptions and the inactive state (inactive items become usable again). Back up first; run as the migration login; delete the V062 row from
-- dbo.SchemaVersion; redeploy the application version before V062.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'prj.WbsBaselineItem', N'U') IS NOT NULL DROP TABLE prj.WbsBaselineItem;
IF OBJECT_ID(N'prj.WbsBaseline', N'U') IS NOT NULL DROP TABLE prj.WbsBaseline;
IF OBJECT_ID(N'prj.WbsTemplateItem', N'U') IS NOT NULL DROP TABLE prj.WbsTemplateItem;
IF OBJECT_ID(N'prj.WbsTemplate', N'U') IS NOT NULL DROP TABLE prj.WbsTemplate;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_WbsItem_Status') ALTER TABLE prj.WbsItem DROP CONSTRAINT CK_prj_WbsItem_Status;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_prj_WbsItem_Status') ALTER TABLE prj.WbsItem DROP CONSTRAINT DF_prj_WbsItem_Status;
GO
IF COL_LENGTH(N'prj.WbsItem', N'NodeType') IS NOT NULL ALTER TABLE prj.WbsItem DROP COLUMN NodeType;
IF COL_LENGTH(N'prj.WbsItem', N'Status') IS NOT NULL ALTER TABLE prj.WbsItem DROP COLUMN Status;
IF COL_LENGTH(N'prj.WbsItem', N'Description') IS NOT NULL ALTER TABLE prj.WbsItem DROP COLUMN Description;
GO
