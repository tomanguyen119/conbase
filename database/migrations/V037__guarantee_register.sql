-- Central register of bank guarantees ("chứng thư bảo lãnh") across contracts, with expiry reminders and amendments.
--   ctr.Guarantee gains: StatusDate / StatusNote (when and why it was released, claimed or marked expired), LastReminderStage / RemindedOn
--     (D30 = 30 days before expiry, D7 = 7 days before, EXPIRED = past expiry and still active – each stage is notified once; an extension
--     clears it), and an index for the register (tenant, status, expiry).
--   ctr.GuaranteeExtension: history of bank amendments (new expiry date and/or new amount), one row per amendment, never edited.
-- Guarantees issued for revenue contracts are ours (given to the investor); those on cost contracts are received from suppliers / subcontractors.
-- Only new columns (NULL) and a new table: no existing row is modified.
-- Rollback: database/rollback/V037__guarantee_register.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'ctr.Guarantee', N'StatusDate') IS NULL
    ALTER TABLE ctr.Guarantee ADD StatusDate date NULL;
IF COL_LENGTH(N'ctr.Guarantee', N'StatusNote') IS NULL
    ALTER TABLE ctr.Guarantee ADD StatusNote nvarchar(500) NULL;
IF COL_LENGTH(N'ctr.Guarantee', N'LastReminderStage') IS NULL
    ALTER TABLE ctr.Guarantee ADD LastReminderStage nvarchar(10) NULL;
IF COL_LENGTH(N'ctr.Guarantee', N'RemindedOn') IS NULL
    ALTER TABLE ctr.Guarantee ADD RemindedOn date NULL;
GO
IF OBJECT_ID(N'ctr.CK_ctr_Guarantee_ReminderStage', N'C') IS NULL
    ALTER TABLE ctr.Guarantee ADD CONSTRAINT CK_ctr_Guarantee_ReminderStage CHECK (LastReminderStage IS NULL OR LastReminderStage IN (N'D30', N'D7', N'EXPIRED'));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Guarantee_Register' AND object_id = OBJECT_ID(N'ctr.Guarantee'))
    CREATE NONCLUSTERED INDEX IX_ctr_Guarantee_Register ON ctr.Guarantee (TenantId, Status, ExpiryDate) INCLUDE (ContractId, Amount);
GO
IF OBJECT_ID(N'ctr.GuaranteeExtension', N'U') IS NULL
CREATE TABLE ctr.GuaranteeExtension (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_GuaranteeExtension PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_GuaranteeExtension_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    GuaranteeId bigint NOT NULL CONSTRAINT FK_ctr_GuaranteeExtension_GuaranteeId FOREIGN KEY REFERENCES ctr.Guarantee (Id),
    AmendmentNo nvarchar(100) NULL,
    AmendmentDate date NOT NULL,
    OldExpiryDate date NOT NULL,
    NewExpiryDate date NOT NULL,
    OldAmount decimal(19,4) NOT NULL,
    NewAmount decimal(19,4) NOT NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_GuaranteeExtension_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_ctr_GuaranteeExtension_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_ctr_GuaranteeExtension_Amount CHECK (NewAmount > 0 AND OldAmount > 0),
    CONSTRAINT CK_ctr_GuaranteeExtension_Expiry CHECK (NewExpiryDate >= OldExpiryDate),
    CONSTRAINT CK_ctr_GuaranteeExtension_Change CHECK (NewExpiryDate <> OldExpiryDate OR NewAmount <> OldAmount)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_GuaranteeExtension_GuaranteeId' AND object_id = OBJECT_ID(N'ctr.GuaranteeExtension'))
    CREATE NONCLUSTERED INDEX IX_ctr_GuaranteeExtension_GuaranteeId ON ctr.GuaranteeExtension (GuaranteeId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_GuaranteeExtension_TenantId' AND object_id = OBJECT_ID(N'ctr.GuaranteeExtension'))
    CREATE NONCLUSTERED INDEX IX_ctr_GuaranteeExtension_TenantId ON ctr.GuaranteeExtension (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_GuaranteeExtension_CreatedBy' AND object_id = OBJECT_ID(N'ctr.GuaranteeExtension'))
    CREATE NONCLUSTERED INDEX IX_ctr_GuaranteeExtension_CreatedBy ON ctr.GuaranteeExtension (CreatedBy);
GO
