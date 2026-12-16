-- V068 Semantic layer for project cost by WBS (docs/18-project-cost-management.md §5 "Dashboard chi phí", pattern V019):
--   - system dimension WBS ("Hạng mục WBS": key = WBS code, label = WBS name) bound on WBS_ITEM (V019) and the V067 sources COST_CONTROL, COST_MONTHLY, BOQ_MAPPING,
--     COST_SETTLEMENT. A WBS code is unique inside a project only: analyse by WBS together with the PROJECT filter (the dashboard template does).
--   - 13 system measures (WBS_BUDGET … WBS_OVER_BUDGET; WBS_OVERDUE_ITEMS of V019 is unrelated and untouched) over those sources: budget / committed / incurred / paid / forecast cost to complete after allocation, monthly
--     plan vs incurred, settled cost, and KPI formulas. They feed the role template COST_WBS (code: DashboardTemplates) – no data is copied.
-- Only rows of the semantic model are added (TenantId NULL, IsSystem = 1); no business data is read or changed.
-- Rollback: database/rollback/V068__cost_wbs_measures.down.sql (refused while saved reports / dashboards / tenant formulas use them).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF NOT EXISTS (SELECT 1 FROM rpt.DataSource WHERE SourceCode = N'COST_CONTROL')
    THROW 50068, N'V068 requires V067 (Report Studio cost sources).', 1;
GO

-- ---------------------------------------------------------------- dimension WBS + bindings
MERGE rpt.Dimension AS t
USING (VALUES (N'WBS', N'Hạng mục WBS', N'Theo mã hạng mục WBS (duy nhất trong một dự án – dùng cùng bộ lọc dự án); tên hạng mục là nhãn. Chi phí chưa phân bổ WBS hiện ở giá trị trống.',
               N'ATTRIBUTE')) AS s(Code, Name, Description, DimType)
ON t.TenantId IS NULL AND t.DimensionCode = s.Code
WHEN MATCHED THEN UPDATE SET DisplayName = s.Name, Description = s.Description, DimensionType = s.DimType, HomeSourceId = NULL, Hierarchy = NULL,
    IsSystem = 1, IsActive = 1
WHEN NOT MATCHED THEN INSERT (TenantId, DimensionCode, DisplayName, Description, DimensionType, HomeSourceId, Hierarchy, IsSystem, IsActive)
    VALUES (NULL, s.Code, s.Name, s.Description, s.DimType, NULL, NULL, 1, 1);
GO
DECLARE @b TABLE (Dim nvarchar(50), Src nvarchar(50), KeyField nvarchar(50), LabelField nvarchar(50), Note nvarchar(255));
INSERT @b VALUES
 (N'WBS', N'WBS_ITEM', N'wbsCode', N'wbsName', NULL),
 (N'WBS', N'COST_CONTROL', N'wbsCode', N'wbsName', NULL),
 (N'WBS', N'COST_MONTHLY', N'wbsCode', N'wbsName', NULL),
 (N'WBS', N'BOQ_MAPPING', N'wbsCode', N'wbsName', N'WBS đích của dòng liên kết'),
 (N'WBS', N'COST_SETTLEMENT', N'wbsCode', N'wbsName', N'WBS của dòng quyết toán');
MERGE rpt.DimensionBinding AS t
USING (
    SELECT d.Id AS DimensionId, s.Id AS DataSourceId, kf.Id AS KeyFieldId, lf.Id AS LabelFieldId, b.Note
    FROM @b b
    JOIN rpt.Dimension d ON d.TenantId IS NULL AND d.DimensionCode = b.Dim
    JOIN rpt.DataSource s ON s.SourceCode = b.Src
    JOIN rpt.DataSourceField kf ON kf.DataSourceId = s.Id AND kf.FieldCode = b.KeyField
    LEFT JOIN rpt.DataSourceField lf ON lf.DataSourceId = s.Id AND lf.FieldCode = b.LabelField
) AS s ON t.DimensionId = s.DimensionId AND t.DataSourceId = s.DataSourceId
WHEN MATCHED THEN UPDATE SET KeyFieldId = s.KeyFieldId, LabelFieldId = s.LabelFieldId, Note = s.Note
WHEN NOT MATCHED THEN INSERT (DimensionId, DataSourceId, KeyFieldId, LabelFieldId, Note) VALUES (s.DimensionId, s.DataSourceId, s.KeyFieldId, s.LabelFieldId, s.Note);
GO

-- ---------------------------------------------------------------- measures
DECLARE @m TABLE (Code nvarchar(50), Name nvarchar(255), Description nvarchar(1000), Kind nvarchar(10), Src nvarchar(50), Field nvarchar(50),
                  Agg nvarchar(20), Filters nvarchar(2000), Expr nvarchar(1000), Unit nvarchar(20), Decimals tinyint, NullRule nvarchar(10), ScopeNote nvarchar(500));
INSERT @m VALUES
 (N'WBS_BUDGET', N'Ngân sách (theo WBS)', N'Ngân sách hiện hành theo hạng mục WBS × mã chi phí (cùng tổng với Ngân sách được duyệt, tách được theo WBS).', N'BASE', N'COST_CONTROL', N'budget', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', N'Phiên bản ngân sách hiện hành.'),
 (N'WBS_COMMITTED', N'Cam kết (theo WBS)', N'Chi phí cam kết sau phân bổ WBS / mã chi phí (như màn hình Kiểm soát chi phí).', N'BASE', N'COST_CONTROL', N'committed', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', N'Sổ chi phí dự án sau phân bổ.'),
 (N'WBS_INCURRED', N'Thực hiện (theo WBS)', N'Chi phí thực tế (đã thực hiện) sau phân bổ WBS / mã chi phí.', N'BASE', N'COST_CONTROL', N'incurred', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', N'Sổ chi phí dự án sau phân bổ.'),
 (N'WBS_PAID', N'Đã thanh toán (theo WBS)', N'Chi phí đã thanh toán theo WBS / mã chi phí trên sổ (không phân bổ lại).', N'BASE', N'COST_CONTROL', N'paid', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'WBS_FORECAST_ETC', N'Chi phí dự báo để hoàn thành (ETC)', N'Chi phí còn lại theo lần dự báo gần nhất của từng WBS × mã chi phí. Ô chưa có dự báo tính 0 – EAC đầy đủ xem ở Kiểm soát chi phí.', N'BASE', N'COST_CONTROL', N'forecastEtc', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', N'Chỉ ô đã có dự báo.'),
 (N'WBS_UNCOMMITTED', N'Ngân sách chưa cam kết', N'Ngân sách − cam kết theo WBS × mã chi phí (âm = cam kết vượt ngân sách).', N'BASE', N'COST_CONTROL', N'budgetUncommitted', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'WBS_PLANNED_MONTH', N'Kế hoạch chi phí theo tháng', N'Ngân sách hiện hành phân kỳ theo tháng (V064), theo WBS × mã chi phí.', N'BASE', N'COST_MONTHLY', N'planned', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', N'Chỉ dòng ngân sách đã phân kỳ.'),
 (N'WBS_INCURRED_MONTH', N'Chi phí thực hiện theo tháng', N'Chi phí thực tế sau phân bổ theo tháng ghi sổ, theo WBS × mã chi phí.', N'BASE', N'COST_MONTHLY', N'incurred', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'WBS_SETTLED_COST', N'Chi phí đã quyết toán', N'Chi phí thực hiện đã chốt trong các quyết toán đang hiệu lực (đã duyệt hoặc đang chờ duyệt mở lại).', N'BASE', N'COST_SETTLEMENT', N'incurred', N'SUM',
    N'[{"field":"status","op":"IN","values":["APPROVED","REOPEN_PENDING"]}]', NULL, N'MONEY', 0, N'ZERO', N'Số chốt khi trình duyệt.'),
 (N'WBS_SETTLEMENT_COUNT', N'Số quyết toán hiệu lực', N'Số quyết toán chi phí đã duyệt (kể cả đang chờ duyệt mở lại).', N'BASE', N'COST_SETTLEMENT', N'settlementNo', N'COUNT_DISTINCT',
    N'[{"field":"status","op":"IN","values":["APPROVED","REOPEN_PENDING"]}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'WBS_COMMITTED_PCT', N'Tỷ lệ cam kết / ngân sách (WBS)', N'Cam kết / Ngân sách × 100% theo WBS. Không có ngân sách → để trống.', N'FORMULA', NULL, NULL, NULL, NULL, N'PCT([WBS_COMMITTED], [WBS_BUDGET])', N'PERCENT', 1, N'NULL', NULL),
 (N'WBS_INCURRED_PCT', N'Tỷ lệ thực hiện / ngân sách (WBS)', N'Thực hiện / Ngân sách × 100% theo WBS. Không có ngân sách → để trống.', N'FORMULA', NULL, NULL, NULL, NULL, N'PCT([WBS_INCURRED], [WBS_BUDGET])', N'PERCENT', 1, N'NULL', NULL),
 (N'WBS_OVER_BUDGET', N'Cam kết vượt ngân sách', N'Cam kết − Ngân sách. Dương = cam kết đã vượt ngân sách.', N'FORMULA', NULL, NULL, NULL, NULL, N'[WBS_COMMITTED] - [WBS_BUDGET]', N'MONEY', 0, N'ZERO', NULL);
MERGE rpt.Measure AS t
USING (
    SELECT m.*, s.Id AS SourceId, f.Id AS FieldId
    FROM @m m
    LEFT JOIN rpt.DataSource s ON s.SourceCode = m.Src
    LEFT JOIN rpt.DataSourceField f ON f.DataSourceId = s.Id AND f.FieldCode = m.Field
) AS s ON t.TenantId IS NULL AND t.MeasureCode = s.Code
WHEN MATCHED THEN UPDATE SET DisplayName = s.Name, Description = s.Description, Kind = s.Kind, DataSourceId = s.SourceId, FieldId = s.FieldId,
    Aggregate = s.Agg, FilterJson = s.Filters, Expression = s.Expr, Unit = s.Unit, DecimalPlaces = s.Decimals, NullRule = s.NullRule,
    ScopeNote = s.ScopeNote, IsSystem = 1, Status = N'ACTIVE'
WHEN NOT MATCHED THEN INSERT (TenantId, MeasureCode, DisplayName, Description, Kind, DataSourceId, FieldId, Aggregate, FilterJson, Expression, Unit,
    DecimalPlaces, NullRule, ScopeNote, Version, Status, IsSystem)
    VALUES (NULL, s.Code, s.Name, s.Description, s.Kind, s.SourceId, s.FieldId, s.Agg, s.Filters, s.Expr, s.Unit, s.Decimals, s.NullRule, s.ScopeNote, 1, N'ACTIVE', 1);
GO
INSERT rpt.MeasureVersion (MeasureId, Version, DefinitionJson, ChangeNote)
SELECT m.Id, m.Version,
       (SELECT m.Kind AS kind, m.DataSourceId AS dataSourceId, m.FieldId AS fieldId, m.Aggregate AS aggregate, m.FilterJson AS filterJson,
               m.Expression AS expression, m.Unit AS unit, m.NullRule AS nullRule FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
       N'Định nghĩa hệ thống ban đầu (V068)'
FROM rpt.Measure m
WHERE m.TenantId IS NULL AND m.MeasureCode IN (N'WBS_BUDGET', N'WBS_COMMITTED', N'WBS_INCURRED', N'WBS_PAID', N'WBS_FORECAST_ETC', N'WBS_UNCOMMITTED', N'WBS_PLANNED_MONTH', N'WBS_INCURRED_MONTH', N'WBS_SETTLED_COST', N'WBS_SETTLEMENT_COUNT', N'WBS_COMMITTED_PCT', N'WBS_INCURRED_PCT', N'WBS_OVER_BUDGET')
  AND NOT EXISTS (SELECT 1 FROM rpt.MeasureVersion v WHERE v.MeasureId = m.Id AND v.Version = m.Version);
GO
-- every BASE measure must have resolved its source and field
IF EXISTS (SELECT 1 FROM rpt.Measure WHERE TenantId IS NULL AND MeasureCode IN (N'WBS_BUDGET', N'WBS_COMMITTED', N'WBS_INCURRED', N'WBS_PAID', N'WBS_FORECAST_ETC', N'WBS_UNCOMMITTED', N'WBS_PLANNED_MONTH', N'WBS_INCURRED_MONTH', N'WBS_SETTLED_COST', N'WBS_SETTLEMENT_COUNT', N'WBS_COMMITTED_PCT', N'WBS_INCURRED_PCT', N'WBS_OVER_BUDGET') AND Kind = N'BASE' AND (DataSourceId IS NULL OR FieldId IS NULL))
    THROW 50068, N'V068: a WBS_ measure did not resolve its source field.', 1;
GO
