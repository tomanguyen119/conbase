-- Rollback V098 (dòng điều chỉnh HĐ / đơn mua từ kết quả chọn thầu, phân bổ điều chỉnh vào nghiệm thu, duyệt kiểm kê có chênh lệch).
-- Refused while data of these features exists: contract / purchase-order adjustment lines, acceptances carrying an adjustment share, stock counts
-- waiting for approval or ever sent to the approval workflow. Those are commitments, accepted values and stock decisions already recorded – retire
-- them only by a decided procedure (cancel the drafts, let pending approvals finish, re-issue documents without adjustments).
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -I -i V098__award_adjustments_stock_count_approval.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 98.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'ctr.ContractAdjustment', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM ctr.ContractAdjustment)
        THROW 50098, N''V098 rollback refused: contracts carry adjustment lines (ctr.ContractAdjustment).'', 1;');
IF OBJECT_ID(N'pur.PurchaseOrderAdjustment', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM pur.PurchaseOrderAdjustment)
        THROW 50098, N''V098 rollback refused: purchase orders carry adjustment lines (pur.PurchaseOrderAdjustment).'', 1;');
IF COL_LENGTH(N'acp.Acceptance', N'AdjustmentAmount') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM acp.Acceptance WHERE AdjustmentAmount <> 0)
        THROW 50098, N''V098 rollback refused: acceptances carry a share of contract adjustments (acp.Acceptance.AdjustmentAmount).'', 1;');
IF COL_LENGTH(N'inv.StockCount', N'WorkflowInstanceId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM inv.StockCount WHERE WorkflowInstanceId IS NOT NULL OR Status = N''PENDING_APPROVAL'')
        THROW 50098, N''V098 rollback refused: stock counts went through the approval workflow (inv.StockCount.WorkflowInstanceId).'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'inv.CK_inv_StockCount_Status', N'C') IS NOT NULL ALTER TABLE inv.StockCount DROP CONSTRAINT CK_inv_StockCount_Status;
ALTER TABLE inv.StockCount ADD CONSTRAINT CK_inv_StockCount_Status CHECK (Status IN (N'DRAFT', N'COUNTING', N'COMPLETED', N'ADJUSTED'));
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockCount_WorkflowInstanceId' AND object_id = OBJECT_ID(N'inv.StockCount'))
    DROP INDEX IX_inv_StockCount_WorkflowInstanceId ON inv.StockCount;
IF OBJECT_ID(N'inv.FK_inv_StockCount_WorkflowInstanceId', N'F') IS NOT NULL ALTER TABLE inv.StockCount DROP CONSTRAINT FK_inv_StockCount_WorkflowInstanceId;
IF COL_LENGTH(N'inv.StockCount', N'WorkflowInstanceId') IS NOT NULL ALTER TABLE inv.StockCount DROP COLUMN WorkflowInstanceId;
IF OBJECT_ID(N'acp.DF_acp_Acceptance_AdjustmentAmount', N'D') IS NOT NULL ALTER TABLE acp.Acceptance DROP CONSTRAINT DF_acp_Acceptance_AdjustmentAmount;
IF COL_LENGTH(N'acp.Acceptance', N'AdjustmentAmount') IS NOT NULL ALTER TABLE acp.Acceptance DROP COLUMN AdjustmentAmount;
IF OBJECT_ID(N'pur.PurchaseOrderAdjustment', N'U') IS NOT NULL DROP TABLE pur.PurchaseOrderAdjustment;
IF OBJECT_ID(N'ctr.ContractAdjustment', N'U') IS NOT NULL DROP TABLE ctr.ContractAdjustment;
COMMIT;
GO
