# Đợt 6 – Dự án, hiện trường và nguồn lực (thiết kế)

Ngày: 21/12/2026. Trạng thái: **đã duyệt 21/12/2026 – phương án A cho cả 4 điểm mục 6 (BAD-030)**.
Nguồn: `discovery/B_project_wbs_site.md` (A–D, BUG-01…07), `discovery/E_resources_workflow_ux.md` (A3, A4, C),
quyết định chờ duyệt BAD-P28, BAD-P30, BAD-P31 (`docs/conbase-architecture-governance/06-decisions/pending-decisions.md`).

Nguyên tắc (giữ nguyên ràng buộc chung):
- Dùng lại bảng có sẵn trước khi tạo bảng mới; không tạo bảng trùng (`prj.Phase`, `prj.Milestone`,
  `ops.ProgressEntry.ContractId`, `ops.SiteDiaryManpower`, danh mục tài liệu `ASBUILT`, mốc `HANDOVER`, engine `wf`).
- Mọi bước duyệt đi qua `wf` (không thêm kiểm quyền `*.approve` song song – BAD-P34).
- Không đổi kết quả của chứng từ lịch sử đã duyệt: quy tắc mới chỉ áp cho chứng từ tạo sau khi bật.
- Mọi thay đổi DB có migration + rollback, tương thích SQL 2014.
- Không hard-code quy trình một doanh nghiệp: điều kiện đóng dự án, ITP bắt buộc hay không… là cài đặt theo công ty (`core.Setting`).

## 1. Sửa lỗi (không cần quyết định nghiệp vụ mới)

> **Cập nhật 21/12/2026 (D6-01):** kiểm lại trên mã hiện tại – B-BUG-01, 03, 05, 07 **đã được sửa ở Đợt 1** (D1-01, D1-03; W2-08).
> Không đổi mã. Hai điểm khác bảng dưới, giữ như Đợt 1: BUG-05 trả 400 lỗi trường `boqItemId` (không phải 422);
> báo cáo bị từ chối vẫn chặn xóa hạng mục WBS (giữ lịch sử – dùng ngừng sử dụng thay cho xóa). Chi tiết: `changelog/D6-01.md`.

| Mã | Lỗi | Hướng sửa |
|---|---|---|
| B-BUG-01 | Dự án đã HỦY có thể được kích hoạt lại khi workflow `PROJECT_ACTIVATION` còn chờ | Hủy dự án hủy luôn yêu cầu duyệt đang chờ; handler duyệt kiểm lại trạng thái PLANNING dưới khóa |
| B-BUG-03 | WBS INACTIVE vẫn tính trọng số | `Compute` bỏ hạng mục INACTIVE khỏi mẫu số |
| B-BUG-05 | Báo cáo tiến độ gắn BOQ item của WBS khác | Kiểm `BoqItem.WbsItemId` = WBS của báo cáo (nếu BOQ item có WBS) |
| B-BUG-07 | Đếm cả báo cáo đã xóa/bị từ chối khi chặn xóa WBS | Chỉ đếm báo cáo còn hiệu lực |
| E-BUG-06 | Kho bị khóa nhập/xuất suốt lúc chờ duyệt kiểm kê | Đã thuộc Đợt 1/2 – kiểm lại, không làm lại |

B-BUG-02 (nghiệm thu khi dự án COMPLETED/ON_HOLD) và B-BUG-04 (điều kiện đóng dự án) đã được xử lý một phần ở Đợt 2
(D2-3, BAD-018 – thiết bị chặn đóng). Đợt 6 hoàn thiện ở mục 2.3.

## 2. Vòng đời dự án

### 2.1 Change Request phạm vi / tiến độ (chưa có)
- Dùng `wf` loại chứng từ mới `PROJECT_CHANGE_REQUEST`; bảng `prj.ChangeRequest` (đầu) + `prj.ChangeRequestItem`
  (WBS, ngày cũ/mới, khối lượng cũ/mới, chi phí ước tính). Không trùng `ctr.Variation` (phát sinh hợp đồng với CĐT/thầu phụ):
  CR là thay đổi nội bộ; khi CR có ảnh hưởng hợp đồng thì CR **liên kết** tới Variation, không sao chép số liệu.
- Khi bật cài đặt `project.schedule.changeRequired`, sửa ngày WBS sau baseline đã duyệt chỉ đi qua CR.

### 2.2 Baseline tiến độ có duyệt (BAD-P31)
- `prj.WbsBaseline` đã có. Thêm trạng thái DRAFT/PENDING/APPROVED + duyệt qua `wf` loại `WBS_BASELINE`.
- Chỉ một baseline APPROVED "hiện hành" mỗi dự án; so sánh tiến độ dùng baseline hiện hành.
- Kế hoạch tuần: sinh từ công việc (`prj.ProjectTask`) có ngày trong tuần – báo cáo, không bảng mới.

### 2.3 Điều kiện hoàn thành / đóng dự án (B-BUG-04)
- Danh sách kiểm tra cấu hình theo công ty: nghiệm thu chờ duyệt, hồ sơ thanh toán chờ, NCR mở, sự cố mở,
  quyết toán HĐ chưa duyệt, quyết toán chi phí WBS chưa duyệt, thiết bị chưa trả (đã có), hồ sơ hoàn công chưa đủ.
- Đóng dự án trả về danh sách vướng mắc (422 `PROJECT_CLOSE_BLOCKED` + chi tiết), không tự xử lý thay người dùng.

### 2.4 Hoàn công và bàn giao (BAD-P30)
- Hồ sơ hoàn công: dùng tài liệu loại `ASBUILT` sẵn có + checklist theo mẫu công ty (`prj.CloseoutChecklist`, `prj.CloseoutChecklistItem`)
  gắn WBS; trạng thái mục: CHƯA/ĐÃ NỘP/ĐÃ DUYỆT, mỗi mục tham chiếu tài liệu.
- Biên bản bàn giao: dùng mốc `HANDOVER` + yêu cầu duyệt cổng CĐT đã có; thêm `prj.Handover` (phạm vi WBS, ngày, bên nhận,
  thời hạn bảo hành) và liên kết tới `cpt.Approval`. Hết hạn bảo hành → nhắc giải tỏa bảo lãnh bảo hành (đã có danh sách bảo lãnh).
- **Cần xác minh căn cứ:** thành phần hồ sơ hoàn công, thời hạn bảo hành tối thiểu theo loại/cấp công trình
  (Luật Xây dựng, Nghị định về quản lý chất lượng công trình hiện hành). Hệ thống **không** cài sẵn danh mục hay thời hạn pháp định;
  công ty tự khai báo mẫu checklist và thời hạn.

## 3. Hiện trường

### 3.1 Khối lượng theo thầu phụ (BAD-P28)
- Báo cáo tiến độ nhận `ContractId` (cột `ops.ProgressEntry.ContractId` có sẵn) – chỉ HĐ thầu phụ của dự án, dòng HĐ khớp BOQ item.
- Nghiệm thu thầu phụ hiển thị KL hiện trường đã xác nhận theo HĐ; chính sách công ty `acceptance.quantityCap`:
  NONE (như hiện nay) / WARN / BLOCK khi nghiệm thu vượt KL hiện trường đã xác nhận (B-BUG-06). Mặc định WARN cho tenant cũ.

### 3.2 Lệnh giao việc cho tổ đội / thầu phụ
- Dùng công việc (`prj.ProjectTask`) + loại `WORK_ORDER` có khối lượng giao (BOQ item, KL, HĐ thầu phụ hoặc tổ đội);
  không tạo hệ công việc thứ hai.

### 3.3 Tổ đội, ca, chấm công hiện trường
- `res.Crew` (tổ đội: mã, tên, tổ trưởng, thầu phụ hoặc nội bộ), `res.CrewMember` (HrEmployee hoặc người ngoài danh sách có CCCD
  **không bắt buộc**, không lưu ảnh giấy tờ), `res.Shift` (ca theo công ty).
- Chấm công hiện trường: `res.CrewAttendance` (ngày, ca, dự án, WBS, số công) – nhật ký công trường `ops.SiteDiaryManpower`
  lấy tổng từ đây khi có; nhập tay vẫn được cho công ty không dùng chấm công.
- Chi phí nhân công khoán: sinh `fin.ProjectLedger` INCURRED **chỉ khi** chấm công được duyệt và có đơn giá khoán
  (HĐ khoán hoặc đơn giá tổ đội); có WBS/CostCode → chịu cổng `WBS_SETTLED` (cùng nguyên tắc BAD-P26).
  Không trùng chi phí lương HrOnline: nhân viên có hợp đồng lao động không sinh chi phí khoán (kiểm theo `HrEmployeeId`).
- **Cần xác minh căn cứ:** quy định lưu giữ dữ liệu cá nhân người lao động (Nghị định bảo vệ dữ liệu cá nhân) – thiết kế chỉ lưu tối thiểu.

### 3.4 ITP / hold point (BAD-P30)
- `qa.InspectionTestPlan` + `qa.ItpItem` (WBS hoặc loại công việc, bước kiểm, HOLD/WITNESS/REVIEW, bên tham gia).
- Báo cáo tiến độ / nghiệm thu WBS có hold point chưa đạt → cảnh báo hoặc chặn theo cài đặt `quality.itpEnforcement`.
- Phiếu kiểm tra FAIL → đề xuất tạo NCR (không tự tạo – người dùng xác nhận), NCR theo BAD-P29.

### 3.5 Lịch CPM thống nhất
- Hai hệ phụ thuộc (`prj.TaskDependency`, `prj.WbsDependency`) giữ nguyên dữ liệu; một thư viện tính CPM chung,
  tính theo **lịch làm việc** (`WorkCalendar` V092) thay vì ngày lịch. Có test so sánh với kết quả cũ khi lịch = 7 ngày.

## 4. Dashboard theo vai trò
QS, vật tư, mua hàng, kỹ thuật: chỉ đọc từ view `rpt.*`/Report Studio đã có, không bảng mới; mẫu dashboard được gán theo vai trò mẫu (Đợt 5).

## 5. Kiểm thử bắt buộc
- Kịch bản nghiệp vụ #6 (thầu phụ: giao việc → KL → nghiệm thu không vượt) và #12 (đóng dự án có vướng mắc) trong
  `08-validation/business-test-cases.md` phải có test tích hợp chạy ở chế độ thường và `CONBASE_TEST_SQLCOMPAT=legacy`.
- Test trước/sau cho từng lỗi mục 1.
- Chạy lại mô phỏng 10 dự án sau khi gộp.

## 6. Điểm cần chủ sản phẩm quyết định
1. Mặc định `acceptance.quantityCap` cho tenant mới: WARN hay BLOCK?
2. Chi phí nhân công khoán từ chấm công: bật mặc định hay để công ty tự bật?
3. ITP: mặc định cảnh báo hay chặn?
4. Bắt buộc Change Request khi sửa ngày sau baseline: mặc định tắt (khuyến nghị) hay bật?

Các mục 1 (sửa lỗi) không phụ thuộc quyết định trên và có thể làm trước.
