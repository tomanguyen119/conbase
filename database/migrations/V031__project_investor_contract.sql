-- Project ↔ investor contract.
--   prj.Project.InvestorContractId: the revenue contract (INVESTOR / MAIN_CONTRACTOR) of the project chosen as its main contract with the investor.
--   When set, the project's ContractValue follows that contract's current value (original + approved variations) instead of being typed by hand.
--   NULL for every existing project: no data is changed by this script; projects keep their hand-typed value until someone links a contract.
-- Rollback: database/rollback/V031__project_investor_contract.down.sql (drops the link only; contracts and projects are untouched).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON; -- filtered index below
GO
IF COL_LENGTH(N'prj.Project', N'InvestorContractId') IS NULL
    ALTER TABLE prj.Project ADD InvestorContractId bigint NULL
        CONSTRAINT FK_prj_Project_InvestorContractId FOREIGN KEY REFERENCES ctr.Contract (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Project_InvestorContractId' AND object_id = OBJECT_ID(N'prj.Project'))
    CREATE NONCLUSTERED INDEX IX_prj_Project_InvestorContractId ON prj.Project (InvestorContractId) WHERE InvestorContractId IS NOT NULL;
GO
