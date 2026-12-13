-- =============================================================================
-- CONBASE – V004 reference data (system-wide catalogues, TenantId NULL)
-- Hand-written; idempotent MERGE so re-runs never duplicate.
-- =============================================================================
SET NOCOUNT ON;
GO
MERGE core.Currency AS t
USING (VALUES (N'VND', N'Việt Nam Đồng', 0), (N'USD', N'US Dollar', 2), (N'EUR', N'Euro', 2), (N'JPY', N'Japanese Yen', 0),
              (N'CNY', N'Chinese Yuan', 2), (N'KRW', N'Korean Won', 0), (N'SGD', N'Singapore Dollar', 2)) AS s(Code, Name, Dec)
ON t.CurrencyCode = s.Code
WHEN NOT MATCHED THEN INSERT (CurrencyCode, CurrencyName, DecimalPlaces) VALUES (s.Code, s.Name, s.Dec);
GO
MERGE core.Country AS t
USING (VALUES (N'VN', N'Việt Nam'), (N'US', N'Hoa Kỳ'), (N'JP', N'Nhật Bản'), (N'KR', N'Hàn Quốc'), (N'CN', N'Trung Quốc'), (N'DE', N'Đức'),
              (N'IT', N'Ý'), (N'TH', N'Thái Lan'), (N'MY', N'Malaysia'), (N'SG', N'Singapore'), (N'TW', N'Đài Loan'), (N'IN', N'Ấn Độ'),
              (N'ID', N'Indonesia'), (N'ES', N'Tây Ban Nha'), (N'FR', N'Pháp'), (N'GB', N'Vương quốc Anh')) AS s(Code, Name)
ON t.CountryCode = s.Code
WHEN NOT MATCHED THEN INSERT (CountryCode, CountryName) VALUES (s.Code, s.Name);
GO
MERGE core.LookupType AS t
USING (VALUES (N'PROJECT_TYPE', N'Loại dự án'), (N'LEAD_SOURCE', N'Nguồn khách hàng'), (N'TRADE', N'Chuyên ngành thi công'),
              (N'EQUIPMENT_CATEGORY', N'Nhóm thiết bị')) AS s(Code, Name)
ON t.TypeCode = s.Code
WHEN NOT MATCHED THEN INSERT (TypeCode, TypeName, IsSystem) VALUES (s.Code, s.Name, 1);
GO
MERGE core.LookupValue AS t
USING (
    SELECT lt.Id AS LookupTypeId, v.Code, v.Name, v.SortOrder
    FROM (VALUES
        (N'PROJECT_TYPE', N'CIVIL', N'Dân dụng', 1), (N'PROJECT_TYPE', N'INDUSTRIAL', N'Công nghiệp', 2), (N'PROJECT_TYPE', N'INFRASTRUCTURE', N'Hạ tầng kỹ thuật', 3),
        (N'PROJECT_TYPE', N'TRANSPORT', N'Giao thông', 4), (N'PROJECT_TYPE', N'IRRIGATION', N'Thủy lợi', 5), (N'PROJECT_TYPE', N'MEP', N'Cơ điện (MEP)', 6),
        (N'PROJECT_TYPE', N'FITOUT', N'Hoàn thiện nội thất', 7),
        (N'LEAD_SOURCE', N'REFERRAL', N'Giới thiệu', 1), (N'LEAD_SOURCE', N'TENDER_PORTAL', N'Hệ thống đấu thầu quốc gia', 2), (N'LEAD_SOURCE', N'EXISTING_CLIENT', N'Khách hàng cũ', 3),
        (N'LEAD_SOURCE', N'WEBSITE', N'Website', 4), (N'LEAD_SOURCE', N'EVENT', N'Hội thảo / sự kiện', 5),
        (N'TRADE', N'ROUGH', N'Xây dựng phần thô', 1), (N'TRADE', N'STRUCTURE', N'Kết cấu', 2), (N'TRADE', N'ELECTRICAL', N'Điện', 3), (N'TRADE', N'PLUMBING', N'Cấp thoát nước', 4),
        (N'TRADE', N'HVAC', N'Điều hòa thông gió', 5), (N'TRADE', N'FINISHING', N'Hoàn thiện', 6), (N'TRADE', N'PAINTING', N'Sơn', 7), (N'TRADE', N'INTERIOR', N'Nội thất', 8),
        (N'TRADE', N'FIRE', N'Phòng cháy chữa cháy', 9), (N'TRADE', N'FACADE', N'Mặt dựng', 10),
        (N'EQUIPMENT_CATEGORY', N'EARTHMOVING', N'Máy làm đất', 1), (N'EQUIPMENT_CATEGORY', N'LIFTING', N'Thiết bị nâng', 2), (N'EQUIPMENT_CATEGORY', N'CONCRETE', N'Thiết bị bê tông', 3),
        (N'EQUIPMENT_CATEGORY', N'TRANSPORT', N'Phương tiện vận chuyển', 4), (N'EQUIPMENT_CATEGORY', N'SURVEY', N'Thiết bị trắc đạc', 5), (N'EQUIPMENT_CATEGORY', N'SMALL_TOOL', N'Công cụ cầm tay', 6)
    ) AS v(TypeCode, Code, Name, SortOrder)
    JOIN core.LookupType lt ON lt.TypeCode = v.TypeCode
) AS s ON t.TenantId IS NULL AND t.LookupTypeId = s.LookupTypeId AND t.ValueCode = s.Code
WHEN NOT MATCHED THEN INSERT (TenantId, LookupTypeId, ValueCode, ValueName, SortOrder, IsActive) VALUES (NULL, s.LookupTypeId, s.Code, s.Name, s.SortOrder, 1);
GO
MERGE mat.Uom AS t
USING (VALUES
    (N'M', N'Mét', N'LENGTH'), (N'MM', N'Milimét', N'LENGTH'), (N'KM', N'Kilômét', N'LENGTH'),
    (N'M2', N'Mét vuông', N'AREA'), (N'M3', N'Mét khối', N'VOLUME'), (N'L', N'Lít', N'VOLUME'),
    (N'KG', N'Kilôgam', N'WEIGHT'), (N'TAN', N'Tấn', N'WEIGHT'), (N'BAO', N'Bao', N'COUNT'), (N'CAI', N'Cái', N'COUNT'),
    (N'CAY', N'Cây', N'COUNT'), (N'VIEN', N'Viên', N'COUNT'), (N'TAM', N'Tấm', N'COUNT'), (N'CUON', N'Cuộn', N'COUNT'),
    (N'BO', N'Bộ', N'SET'), (N'HT', N'Hệ thống', N'SET'), (N'TB', N'Trọn bộ', N'SET'), (N'CONG', N'Công', N'TIME'),
    (N'CA', N'Ca máy', N'TIME'), (N'GIO', N'Giờ', N'TIME'), (N'NGAY', N'Ngày', N'TIME'), (N'THANG', N'Tháng', N'TIME'),
    (N'LS', N'Trọn gói', N'OTHER')
) AS s(Code, Name, Type)
ON t.TenantId IS NULL AND t.UomCode = s.Code
WHEN NOT MATCHED THEN INSERT (TenantId, UomCode, UomName, UomType) VALUES (NULL, s.Code, s.Name, s.Type);
GO
-- Classification systems are registered as catalogues only. No material is mapped to an
-- international code unless a user maps and verifies it (mat.MaterialCode.IsVerified).
MERGE mat.ClassificationSystem AS t
USING (VALUES (N'UNSPSC', N'United Nations Standard Products and Services Code', N'v26', N'UNDP / GS1 US'),
              (N'MASTERFORMAT', N'MasterFormat', N'2020', N'CSI / CSC'),
              (N'OMNICLASS', N'OmniClass Construction Classification System', N'Table 23 (2012)', N'CSI'),
              (N'UNICLASS', N'Uniclass', N'2015', N'NBS')) AS s(Code, Name, Edition, Publisher)
ON t.SystemCode = s.Code AND t.Edition = s.Edition
WHEN NOT MATCHED THEN INSERT (SystemCode, SystemName, Edition, Publisher) VALUES (s.Code, s.Name, s.Edition, s.Publisher);
GO
