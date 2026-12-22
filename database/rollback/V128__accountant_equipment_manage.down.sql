-- Rollback of V128__accountant_equipment_manage.sql: bỏ quyền eqp.equipment.manage khỏi vai trò ACCOUNTANT hệ thống – chỉ các dòng do V128 thêm
-- (tạo trong vòng 10 phút trước thời điểm ghi V128 vào dbo.SchemaVersion; V128 ghi quyền và SchemaVersion trong cùng một giao dịch).
-- Quyền quản trị viên cấp lại sau đó, và mọi quyền khác, giữ nguyên. Không mất dữ liệu nghiệp vụ.
-- Lưu ý: bản ứng dụng mới vẫn cấp quyền này cho vai trò ACCOUNTANT của tenant TẠO MỚI; chạy rollback khi quay về bản ứng dụng trước V128.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @applied datetime2(3) = (SELECT AppliedAt FROM dbo.SchemaVersion WHERE Version = 128);
IF @applied IS NOT NULL
    DELETE rp
    FROM core.RolePermission rp
    JOIN core.Role r ON r.Id = rp.RoleId AND r.RoleCode = N'ACCOUNTANT' AND r.IsSystem = 1
    JOIN core.Permission p ON p.Id = rp.PermissionId AND p.PermissionCode = N'eqp.equipment.manage'
    WHERE rp.CreatedAt <= @applied AND rp.CreatedAt >= DATEADD(MINUTE, -10, @applied);
DELETE dbo.SchemaVersion WHERE Version = 128;
COMMIT;
