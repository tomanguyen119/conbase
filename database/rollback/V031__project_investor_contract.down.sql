-- Rollback of V031__project_investor_contract.sql (run with the migration account).
-- Removes only the project → investor contract link. Contract values already copied into prj.Project.ContractValue stay as they are.
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Project_InvestorContractId' AND object_id = OBJECT_ID(N'prj.Project'))
    DROP INDEX IX_prj_Project_InvestorContractId ON prj.Project;
IF OBJECT_ID(N'prj.FK_prj_Project_InvestorContractId', N'F') IS NOT NULL ALTER TABLE prj.Project DROP CONSTRAINT FK_prj_Project_InvestorContractId;
IF COL_LENGTH(N'prj.Project', N'InvestorContractId') IS NOT NULL ALTER TABLE prj.Project DROP COLUMN InvestorContractId;
GO
IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NOT NULL DELETE FROM dbo.SchemaVersion WHERE Version = 31;
