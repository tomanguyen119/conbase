-- Payment claim document checklist (checklist chứng từ hồ sơ thanh toán):
--   * acp.PaymentClaimDocument: the documents a payment claim must / may carry (request letter, acceptance minutes, value statement, VAT invoice,
--     guarantees, quality records, custom items). Each item is required or optional, received or not, optionally linked to a stored document
--     (doc.Document). A claim with a required item not received cannot be submitted. Some items are satisfied from data already in Conbase
--     (acceptance minutes in the claim, VAT invoice linked to the claim) – computed by the application, not stored.
-- The contract – acceptance – invoice reconciliation screen reads existing tables only.
-- Only a new table: no existing row is modified (claims created before V045 get their checklist when a user creates it).
-- Rollback: database/rollback/V045__claim_documents.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'acp.PaymentClaimDocument', N'U') IS NULL
CREATE TABLE acp.PaymentClaimDocument (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_acp_PaymentClaimDocument PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    ClaimId bigint NOT NULL,
    SortOrder int NOT NULL,
    DocType nvarchar(30) NOT NULL,
    Title nvarchar(255) NOT NULL,
    IsRequired bit NOT NULL CONSTRAINT DF_acp_PaymentClaimDocument_IsRequired DEFAULT (0),
    IsReceived bit NOT NULL CONSTRAINT DF_acp_PaymentClaimDocument_IsReceived DEFAULT (0),
    ReceivedAt datetime2(3) NULL,
    ReceivedBy bigint NULL,
    DocumentId bigint NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_acp_PaymentClaimDocument_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_acp_PaymentClaimDocument_DocType CHECK (DocType IN (N'REQUEST_LETTER', N'ACCEPTANCE', N'VALUE_STATEMENT', N'VARIATION', N'INVOICE',
        N'ADVANCE_GUARANTEE', N'PERFORMANCE_GUARANTEE', N'QUALITY', N'CUSTOM')),
    CONSTRAINT CK_acp_PaymentClaimDocument_Received CHECK ((IsReceived = 0 AND ReceivedAt IS NULL) OR (IsReceived = 1 AND ReceivedAt IS NOT NULL)),
    CONSTRAINT FK_acp_PaymentClaimDocument_ClaimId FOREIGN KEY (ClaimId) REFERENCES acp.PaymentClaim (Id),
    CONSTRAINT FK_acp_PaymentClaimDocument_DocumentId FOREIGN KEY (DocumentId) REFERENCES doc.Document (Id),
    CONSTRAINT FK_acp_PaymentClaimDocument_ReceivedBy FOREIGN KEY (ReceivedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_acp_PaymentClaimDocument_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_acp_PaymentClaimDocument_UpdatedBy FOREIGN KEY (UpdatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_acp_PaymentClaimDocument_Title' AND object_id = OBJECT_ID(N'acp.PaymentClaimDocument'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_acp_PaymentClaimDocument_Title ON acp.PaymentClaimDocument (ClaimId, Title);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_PaymentClaimDocument_DocumentId' AND object_id = OBJECT_ID(N'acp.PaymentClaimDocument'))
    CREATE NONCLUSTERED INDEX IX_acp_PaymentClaimDocument_DocumentId ON acp.PaymentClaimDocument (DocumentId) WHERE DocumentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_PaymentClaimDocument_ReceivedBy' AND object_id = OBJECT_ID(N'acp.PaymentClaimDocument'))
    CREATE NONCLUSTERED INDEX IX_acp_PaymentClaimDocument_ReceivedBy ON acp.PaymentClaimDocument (ReceivedBy) WHERE ReceivedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_PaymentClaimDocument_CreatedBy' AND object_id = OBJECT_ID(N'acp.PaymentClaimDocument'))
    CREATE NONCLUSTERED INDEX IX_acp_PaymentClaimDocument_CreatedBy ON acp.PaymentClaimDocument (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_PaymentClaimDocument_UpdatedBy' AND object_id = OBJECT_ID(N'acp.PaymentClaimDocument'))
    CREATE NONCLUSTERED INDEX IX_acp_PaymentClaimDocument_UpdatedBy ON acp.PaymentClaimDocument (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
