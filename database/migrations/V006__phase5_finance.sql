-- Phase 5: acceptance, payment claims, payables/receivables, weekly payment plan, payment orders, budget, final settlement.
-- 1) Advances and retention releases are created once per contract (one active document of each kind): enforced by the database,
--    so two clicks or two users can never create the same advance / retention payable twice.
-- 2) Receivables may also come from a retention release (money withheld by the investor and released at final settlement).
-- 3) A bank reference can be recorded only once per bank account (UX_pay_BankTransaction_1 already covers ExternalRef);
--    a confirmed payment order's bank reference is unique per bank account so the same transfer cannot confirm two orders.
-- 4) Supplier invoices get a free-text description.
-- 5) Existing system roles receive the phase-5 grants whose codes existed before (new codes are granted by the bootstrapper):
--      DIRECTOR        : acp.claim.certify
--      ACCOUNTANT      : acp.claim.certify
--      PROJECT_MANAGER : fin.report.view

IF COL_LENGTH(N'fin.ApInvoice', N'Description') IS NULL
    ALTER TABLE fin.ApInvoice ADD Description nvarchar(1000) NULL;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_Receivable_SourceType' AND parent_object_id = OBJECT_ID(N'fin.Receivable'))
    ALTER TABLE fin.Receivable DROP CONSTRAINT CK_fin_Receivable_SourceType;
GO
ALTER TABLE fin.Receivable ADD CONSTRAINT CK_fin_Receivable_SourceType
    CHECK (SourceType IN (N'AR_INVOICE', N'PAYMENT_CLAIM', N'ADVANCE', N'RETENTION_RELEASE', N'OTHER'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_Payable_ContractOnce' AND object_id = OBJECT_ID(N'fin.Payable'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_Payable_ContractOnce ON fin.Payable (ContractId, SourceType)
    WHERE ContractId IS NOT NULL AND SourceType IN (N'ADVANCE', N'RETENTION_RELEASE') AND IsDeleted = 0 AND Status <> N'CANCELLED';
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_Receivable_ContractOnce' AND object_id = OBJECT_ID(N'fin.Receivable'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_Receivable_ContractOnce ON fin.Receivable (ContractId, SourceType)
    WHERE ContractId IS NOT NULL AND SourceType IN (N'ADVANCE', N'RETENTION_RELEASE') AND IsDeleted = 0 AND Status <> N'CANCELLED';
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_PaymentOrder_BankRef' AND object_id = OBJECT_ID(N'pay.PaymentOrder'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_PaymentOrder_BankRef ON pay.PaymentOrder (CompanyId, BankAccountId, BankReference)
    WHERE BankReference IS NOT NULL AND IsDeleted = 0 AND Status = N'CONFIRMED';
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_AcceptanceLine_ContractLine' AND object_id = OBJECT_ID(N'acp.AcceptanceLine'))
    CREATE NONCLUSTERED INDEX IX_acp_AcceptanceLine_ContractLine ON acp.AcceptanceLine (ContractLineId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankTransaction_Account' AND object_id = OBJECT_ID(N'pay.BankTransaction'))
    CREATE NONCLUSTERED INDEX IX_pay_BankTransaction_Account ON pay.BankTransaction (BankAccountId, Status) INCLUDE (Direction, Amount, TxnDate);
GO
INSERT core.RolePermission (TenantId, RoleId, PermissionId, CreatedBy)
SELECT r.TenantId, r.Id, p.Id, NULL
FROM core.Role r
JOIN (VALUES (N'DIRECTOR', N'acp.claim.certify'),
             (N'ACCOUNTANT', N'acp.claim.certify'),
             (N'PROJECT_MANAGER', N'fin.report.view')) AS g(RoleCode, PermissionCode) ON g.RoleCode = r.RoleCode
JOIN core.Permission p ON p.PermissionCode = g.PermissionCode
WHERE r.IsSystem = 1 AND r.IsDeleted = 0
  AND NOT EXISTS (SELECT 1 FROM core.RolePermission x WHERE x.RoleId = r.Id AND x.PermissionId = p.Id);
GO
