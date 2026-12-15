#!/usr/bin/env python3
"""
CONBASE – generator for database/demo/reset-business-data.sql.

The generated script deletes every row of the business tables (projects, partners, materials, contracts, purchasing,
inventory, site, finance, BIM, carbon, tenders, reports, AI runs …) in one transaction, and KEEPS:
  * what the application seeds (tenant, companies, currencies, countries, lookups, roles, permissions, units,
    report semantic layer, workflow definitions, AI tool registry, benchmark definitions);
  * identity and security: users, user-company links, role assignments, groups, sessions, login history,
    MFA, devices, passkeys, security incidents and policies, the audit log;
  * configuration: settings, number sequences, AI settings/provider, field policies, branches, departments,
    fiscal periods, schema version, event consumer checkpoints.
Rows in kept tables that point at deleted business rows are handled explicitly (see KEEP_FIXUPS).

Usage: python3 gen_reset_script.py --password … --schema-db <freshly migrated + seeded DB> --out ../reset-business-data.sql
"""
import argparse, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gen_demo_data as g
import pymssql

KEEP_EXTRA = {
    'core.AppUser', 'core.UserCompany', 'core.RoleAssignment', 'core.UserGroup', 'core.UserGroupMember', 'core.RefreshToken',
    'core.LoginLog', 'core.AuditLog', 'core.Setting', 'core.NumberSequence', 'ai.Setting', 'ai.Provider', 'rpt.FieldPolicy',
    'core.Branch', 'core.Department', 'core.FiscalPeriod', 'core.Company', 'core.Tenant', 'dbo.SchemaVersion',
    'intel.ConsumerCheckpoint',
}

# kept rows that reference business rows (all such references found in the schema are listed; the script stops on any other)
KEEP_FIXUPS = {
    ('core.AppUser', 'core.Partner'): [
        # portal users (client / subcontractor / supplier) of test partners: deactivated and locked, never deleted
        "INSERT INTO #report SELECT N'core.AppUser (người dùng cổng đối tác: khóa + ngừng hoạt động)', COUNT(*), NULL FROM core.AppUser WHERE PartnerId IS NOT NULL;",
        "UPDATE core.AppUser SET PartnerId = NULL, UserType = N'INTERNAL', Status = N'INACTIVE', IsLocked = 1, UpdatedAt = SYSUTCDATETIME() WHERE PartnerId IS NOT NULL AND IsTenantAdmin = 0;",
    ],
    ('core.RoleAssignment', 'prj.Project'): [
        "DELETE FROM core.RoleAssignment WHERE ProjectId IS NOT NULL;",
        "INSERT INTO #report VALUES (N'core.RoleAssignment (phân quyền theo dự án test)', @@ROWCOUNT, NULL);",
    ],
    ('wf.WorkflowDefinition', 'prj.Project'): [
        "DELETE s FROM wf.WorkflowStep s JOIN wf.WorkflowDefinition d ON d.Id = s.DefinitionId WHERE d.ProjectId IS NOT NULL;",
        "DELETE FROM wf.WorkflowDefinition WHERE ProjectId IS NOT NULL;",
        "INSERT INTO #report VALUES (N'wf.WorkflowDefinition (quy trình riêng của dự án test)', @@ROWCOUNT, NULL);",
    ],
}

HEADER = """/* =====================================================================================================================
   CONBASE – XÓA DỮ LIỆU NGHIỆP VỤ (dữ liệu test) – giữ nguyên hệ thống, người dùng, phân quyền, cấu hình, nhật ký bảo mật/audit
   ---------------------------------------------------------------------------------------------------------------------
   Sinh tự động bởi database/demo/generator/gen_reset_script.py – không sửa tay.

   TRƯỚC KHI CHẠY: sao lưu CSDL (BACKUP DATABASE …). Phương án quay lại = khôi phục bản sao lưu đó.
   Chạy bằng tài khoản db_owner (conbase_migrator hoặc sa). Toàn bộ chạy trong MỘT giao dịch: lỗi ở bất kỳ bước nào → hoàn tác hết.

   XÓA: mọi dòng của {clear_n} bảng nghiệp vụ (dự án, đối tác, vật tư, kho, hợp đồng, mua hàng, nghiệm thu, thanh toán, công trường,
        thiết bị, tài chính, BIM, carbon, đấu thầu, báo cáo/dashboard người dùng tạo, lượt chạy AI, thông báo, hàng đợi …).
   GIỮ: {keep_n} bảng hệ thống/định danh/cấu hình – tenant, công ty, người dùng, vai trò, quyền, danh mục, đơn vị tính, tầng ngữ nghĩa
        báo cáo, quy trình duyệt chung, phiên đăng nhập, MFA, thiết bị, nhật ký đăng nhập, audit log, sự cố bảo mật, thiết lập.
   Riêng: người dùng cổng đối tác (gắn với đối tác test) bị khóa + ngừng hoạt động (không xóa); phân quyền theo dự án test và quy trình
        duyệt riêng của dự án test bị xóa.
   ===================================================================================================================== */
-- ►►► Gõ ĐÚNG tên CSDL cần xóa dữ liệu nghiệp vụ vào dòng dưới (ví dụ N'Conbase'), sau khi đã sao lưu.
DECLARE @XacNhanCsdl sysname = N'';
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
DECLARE @Db sysname = DB_NAME();
IF OBJECT_ID(N'prj.Project') IS NULL
BEGIN
    RAISERROR(N'Từ chối: CSDL "%s" không có lược đồ CONBASE (chọn đúng CSDL).', 16, 1, @Db);
    SET NOEXEC ON;
END
ELSE IF ISNULL(@XacNhanCsdl, N'') <> @Db
BEGIN
    RAISERROR(N'Từ chối: chưa xác nhận. Sao lưu CSDL "%s" trước, rồi gõ đúng tên CSDL vào @XacNhanCsdl ở đầu script.', 16, 1, @Db);
    SET NOEXEC ON;
END;
GO
IF OBJECT_ID('tempdb..#report') IS NOT NULL DROP TABLE #report;
CREATE TABLE #report (TableName nvarchar(300), RowsDeleted int, Note nvarchar(4000));
BEGIN TRY
    BEGIN TRANSACTION;
"""

FOOTER = """
    COMMIT TRANSACTION;
    SELECT TableName AS [Bảng], RowsDeleted AS [Số dòng], Note AS [Ghi chú] FROM #report WHERE RowsDeleted > 0 OR Note IS NOT NULL ORDER BY TableName;
    SELECT SUM(RowsDeleted) AS [Tổng số dòng đã xóa/sửa], N'HOÀN TẤT – đã ghi (COMMIT)' AS [Kết quả] FROM #report;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @msg nvarchar(4000) = ERROR_MESSAGE();
    RAISERROR(N'LỖI – đã HOÀN TÁC toàn bộ, CSDL không thay đổi: %s', 16, 1, @msg);
END CATCH;
GO
SET NOEXEC OFF;
"""

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--server', default='localhost'); ap.add_argument('--port', default=1433, type=int)
    ap.add_argument('--user', default='sa'); ap.add_argument('--password', required=True)
    ap.add_argument('--schema-db', required=True); ap.add_argument('--out', required=True)
    a = ap.parse_args()
    cx = pymssql.connect(server=a.server, port=a.port, user=a.user, password=a.password, database=a.schema_db, autocommit=True)
    S = g.load_schema(cx.cursor())
    keep = ({k for k, t in S.items() if t['rows']} | KEEP_EXTRA | {k for k in S if k.startswith('sec.')}) & set(S)
    clear = sorted(set(S) - keep)
    # every reference from a kept table into a cleared one must be handled
    for k in sorted(keep):
        for f in S[k]['fks']:
            pk = f"{f['rschema']}.{f['rtable']}"
            if pk in clear and (k, pk) not in KEEP_FIXUPS:
                sys.exit(f'unhandled reference {k} -> {pk}: add it to KEEP_FIXUPS')
    q = lambda k: '[' + k.replace('.', '].[') + ']'
    out = [HEADER.format(clear_n=len(clear), keep_n=len(keep))]
    out.append('    -- 1. kept rows that point at business rows')
    for (k, pk), stmts in KEEP_FIXUPS.items():
        if k in S and pk in S:
            out += ['    ' + s for s in stmts]
    out.append('    -- 2. constraints of the business tables off while they are emptied (all of them end up empty)')
    out += [f'    ALTER TABLE {q(k)} NOCHECK CONSTRAINT ALL;' for k in clear]
    out.append('    -- 3. empty the business tables')
    for k in clear:
        out.append(f"    DELETE FROM {q(k)}; INSERT INTO #report VALUES (N'{k}', @@ROWCOUNT, NULL);")
    out.append('    -- 4. constraints back on and re-validated (trusted)')
    out += [f'    ALTER TABLE {q(k)} WITH CHECK CHECK CONSTRAINT ALL;' for k in clear]
    out.append(FOOTER)
    with open(a.out, 'w', encoding='utf-8-sig', newline='\r\n') as fh:
        fh.write('\n'.join(out))
    print(f'{a.out}: clears {len(clear)} tables, keeps {len(keep)}')

if __name__ == '__main__':
    main()
