-- Rollback of V073. Refused while DIRECT_DELIVERY activity records exist.
-- After running: DELETE dbo.SchemaVersion WHERE Version = 73; and deploy the application version before V073.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM esg.ActivityRecord WHERE SourceType = N'DIRECT_DELIVERY')
    THROW 50073, N'Còn bản ghi phát thải nguồn DIRECT_DELIVERY – không thể rollback V073.', 1;
GO
IF OBJECT_ID(N'esg.CK_esg_ActivityRecord_SourceType', N'C') IS NOT NULL
    ALTER TABLE esg.ActivityRecord DROP CONSTRAINT CK_esg_ActivityRecord_SourceType;
ALTER TABLE esg.ActivityRecord ADD CONSTRAINT CK_esg_ActivityRecord_SourceType
    CHECK (SourceType IN (N'MANUAL', N'STOCK_ISSUE', N'STOCK_RETURN', N'EQUIPMENT_USAGE'));
GO
