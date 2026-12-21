# 05 – Cấu hình nghiệp vụ doanh nghiệp (thiết kế Đợt 5)

Yêu cầu: Master Prompt Phần III. Hiện trạng: `discovery/A` mục 1 và mục 8 (khoảng trống 1, 2, 6, 7).
Phạm vi Đợt 5: loại hình doanh nghiệp, gói cấu hình mặc định, bật/tắt phân hệ, vai trò mẫu mở rộng, quản trị danh mục và định dạng số chứng từ.
Trạng thái cấu hình được, trường tùy biến, mẫu in và hợp nhất tập đoàn thuộc Đợt 7 (`07_GROUP_CONSOLIDATION.md`).

## 1. Nguyên tắc

1. **Dùng lại bảng có sẵn, không tạo bảng trùng.** Tham số theo tenant / công ty lưu ở `core.Setting` (đã có: TenantId, CompanyId, Key, Value). Danh mục dùng `core.LookupValue` (đã cho phép dòng riêng của tenant). Số chứng từ dùng `core.NumberSequence` (đã có Prefix, Padding). Vai trò dùng `sec.Role` / `sec.RolePermission`; quy trình duyệt dùng `wf.WorkflowDefinition`.
2. **Áp gói cấu hình chỉ thêm, không xóa.** Áp một loại hình chỉ thêm vai trò mẫu, quy trình mẫu và giá trị danh mục còn thiếu, và đặt trạng thái bật/tắt phân hệ. Không xóa, không sửa vai trò, quy trình hay dữ liệu người dùng đã tạo. Luôn có bước xem trước (danh sách thay đổi) trước khi áp, và ghi audit.
3. **Tắt phân hệ không xóa dữ liệu và không tự động.** Chỉ quản trị viên tắt, sau khi xem số chứng từ đang mở của phân hệ đó. Khi tắt: menu ẩn, API của phân hệ trả 403 `MODULE_DISABLED` cho thao tác ghi và đọc; dữ liệu giữ nguyên; bật lại là dùng tiếp. Các phân hệ lõi (Quản trị, Dự án, Đối tác, Phê duyệt) không tắt được.
4. **Không điền sẵn giá trị pháp lý.** Gói cấu hình không chứa tỷ lệ, đơn giá, định mức hay mức thuế.
5. **Kiểm quyền ở server, TenantId lấy từ danh tính.** Chỉ người có quyền quản trị cấu hình (`admin.config`) xem / áp / bật tắt.
6. **SQL chạy được trên SQL Server 2014.**

## 2. Loại hình doanh nghiệp

Danh mục tĩnh trong mã (`Application/BusinessConfig/BusinessModelCatalog.cs`, có kiểm thử): Chủ đầu tư, Ban QLDA, Tổng thầu / EPC, Nhà thầu chính, Nhà thầu phụ, Tư vấn thiết kế, Tư vấn giám sát, Cung ứng vật tư, Tập đoàn (nhiều công ty).
Tenant chọn **một hoặc nhiều** loại hình (lưu `core.Setting` khóa `business.models`, giá trị là danh sách mã cách nhau bằng dấu phẩy, đọc / ghi bằng mã C#, không dùng STRING_SPLIT).
Mỗi loại hình khai báo: phân hệ đề xuất bật, vai trò mẫu, quy trình duyệt mẫu (loại chứng từ + bước theo vai trò), giá trị danh mục bổ sung (chỉ tên gọi, không số liệu).
Chọn nhiều loại hình → hợp các phần đề xuất.

## 3. Bật / tắt phân hệ

- Danh sách phân hệ tĩnh trong mã (`ModuleCatalog`): khóa, tên, nhóm menu, các tiền tố route API, phân hệ lõi hay không, phụ thuộc (ví dụ Kho cần Mua sắm hoặc không – ghi rõ trong danh mục).
- Lưu `core.Setting` khóa `module.<key>.enabled` theo tenant, tùy chọn ghi đè theo công ty (CompanyId). Không có dòng → bật (giữ nguyên hành vi hiện tại cho tenant đang dùng).
- Thực thi ở server: middleware / filter đọc cấu hình (có cache ngắn, xóa cache khi đổi) và chặn route thuộc phân hệ đã tắt. Có test cho từng tiền tố route để không phân hệ nào lọt.
- Web: `GET /api/business-config/modules` trả trạng thái; menu ẩn mục của phân hệ tắt; trang cấu hình hiện số chứng từ đang mở trước khi tắt.

## 4. Vai trò mẫu mở rộng

Thêm vai trò mẫu (mã cố định, quyền ghép từ hằng số quyền đã có, không tạo quyền giả): `OWNER_REP` (đại diện CĐT), `PMU` (Ban QLDA), `SUPERVISION_CONSULTANT` (TVGS), `DESIGN_CONSULTANT` (TVTK), `SITE_COMMANDER` (chỉ huy trưởng), `QAQC`, `HSE`, `HR`.
Chỉ tạo khi áp gói và vai trò chưa tồn tại; vai trò đã có không bị sửa. Người dùng bên ngoài (TVGS, CĐT) mặc định phạm vi dữ liệu theo dự án được giao.

## 5. Danh mục và số chứng từ

- API ghi `core.LookupValue` cho dòng riêng tenant (thêm, đổi tên, ngừng dùng; không xóa giá trị đã được chứng từ dùng; giá trị hệ thống chỉ đọc).
- API / màn hình sửa `Prefix` và `Padding` của `core.NumberSequence` theo loại chứng từ và công ty; không cho giảm `Padding` dưới độ dài số hiện tại, không đổi `CurrentValue`; số đã cấp giữ nguyên. Kiểm tra trùng số sau khi đổi tiền tố (unique index đã có theo công ty).

## 6. API

`GET /api/business-config` (loại hình, phân hệ, tóm tắt), `GET /api/business-config/catalog`, `POST /api/business-config/preview` (loại hình → danh sách thay đổi), `POST /api/business-config/apply` (cùng đầu vào, idempotent), `PUT /api/business-config/modules/{key}` (bật / tắt, trả số chứng từ đang mở), `GET/POST/PUT /api/business-config/lookups/...`, `GET/PUT /api/business-config/number-sequences/...`.

## 7. CSDL

Không cần bảng mới. Migration (nếu cần) chỉ thêm quyền `admin.config` và chỉ mục cho `core.Setting(TenantId, CompanyId, [Key])` nếu chưa có; có script rollback.

## 8. Kiểm thử

- Áp gói hai lần → lần hai không thay đổi gì; không xóa / sửa vai trò, quy trình người dùng đã tạo.
- Tắt phân hệ → API ghi và đọc của phân hệ trả 403 `MODULE_DISABLED`, dữ liệu còn nguyên, bật lại dùng tiếp; phân hệ lõi không tắt được; tenant khác không bị ảnh hưởng; ghi đè theo công ty.
- Tenant chưa cấu hình → hành vi như trước (mọi test hiện có vẫn PASS).
- Người không có `admin.config` → 403.
- Đổi tiền tố số chứng từ → chứng từ mới mang tiền tố mới, số cũ giữ nguyên.
- Chạy ở chế độ thường và `CONBASE_TEST_SQLCOMPAT=legacy`.
