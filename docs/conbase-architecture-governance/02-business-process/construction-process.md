# Quy trình Thi công – Tiến độ: Tiến độ tổng thể → Giai đoạn → Hạng mục → Kế hoạch tuần → Giao việc → Báo cáo → Cập nhật → Phân tích chậm tiến độ

Phạm vi: quản lý tiến độ và khối lượng thực hiện của nhà thầu tại công trường. Hai mô hình dữ liệu song song:
**WBS** (`ops`/`prj` WBS, báo cáo tiến độ có xác nhận – nguồn chính thức) và **công việc / Gantt** (`prj.ProjectTask`, quản lý công việc). Đồng bộ **một chiều WBS → Gantt** (W2-08).

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (gồm Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
- Không chặng nào trong luồng này đi qua engine wf (`App/Workflow/WorkflowService.cs`) – chỉ có xác nhận trực tiếp theo quyền + bốn mắt cứng trong mã.
- "Chưa có" = không tìm thấy mã thực thi.

## 1. Các bước

### C1. Tiến độ tổng thể — WBS và mốc dự án
- Tạo WBS: `prj.wbs.manage` (`App/Construction/Construction.cs:300-345`; `App/Construction/WbsBuilder.cs:98` – dự án phải mở). Nguồn: chép dự án khác / mẫu (`WbsBuilder.cs:319,562`),
  từ BOQ (`:350-355`, cần `est.boq.view`), nhập Excel (`:421`, `WBS_IMPORT_CYCLE` `:521`). Tối đa 10 cấp (`WBS_TOO_DEEP`, `:297`).
- Ràng buộc: `WBS_HAS_CHILDREN` (`Construction.cs:338`), `WBS_HAS_PROGRESS` (`:342`), `WBS_IN_USE` (`:346`), `PARENT_INACTIVE` (`WbsBuilder.cs:245`);
  hạng mục "không nhận chi phí" (`:146`) → `WBS_NOT_COST_BEARING` khi ghi sổ (`App/Finance/CostAllocation.cs:533-539`).
- Kiểm / duyệt: **không có** duyệt tiến độ tổng thể (không có loại chứng từ wf cho WBS / tiến độ – `Dom/Constants.cs:74-120`).
- Đường cơ sở (baseline): tạo trực tiếp bằng `prj.wbs.manage` (`WbsBuilder.cs:606-608`), so sánh (`:624`); Gantt có baseline riêng (`App/Work/Gantt.cs:26,57,289`). Baseline **không qua duyệt**,
  không giới hạn số lần đặt lại.

### C2. Giai đoạn và hạng mục
- Giai đoạn = cấp WBS cha; hạng mục = lá WBS. Không có thực thể "giai đoạn" riêng hay cổng chuyển giai đoạn (phase gate). Mốc dự án hiển thị trên Gantt (`Gantt.cs:29`).

### C3. Lập lịch (Gantt / CPM)
- Tạo / sửa công việc: `prj.task.manage` (`App/Work/WorkTasks.cs:420-463`); phụ thuộc FS/SS/FF/SF (`Gantt.cs:72`, `:429-445`): `DEPENDENCY_EXISTS` (`:339`), `DEPENDENCY_CYCLE` (`:141,341`),
  `DEPENDENCY_VIOLATION` khi áp dụng dời lịch (`:416`), `TASK_CLOSED` (`:349`), `PROJECT_NOT_OPEN` (`:261`).
- CPM tính theo **ngày lịch**, không dùng lịch làm việc (`Gantt.cs:72-73`); lịch làm việc (`App/Work/WorkCalendar.cs:17-21`) chỉ dùng cho tải công việc / chấm công.
- Trạng thái và chuyển trạng thái công việc cấu hình theo tenant (`prj.task.config`, `WorkTasks.cs:215-244`): `TRANSITION_NOT_ALLOWED` (`:498`), `WIP_LIMIT` (`:500`), `OPEN_SUBTASKS` (`:503`), `STATUS_IN_USE` (`:244`).

### C4. Kế hoạch tuần — **chưa có**
- Không có chứng từ kế hoạch tuần / kế hoạch tác nghiệp (look-ahead) với khối lượng mục tiêu, nhân lực, máy, vật tư. Có xem tải công việc / năng lực theo người (`App/Work/WorkPlan.cs:162-291`), tham số ở `core.Setting` cấp tenant.

### C5. Giao việc (tổ đội / thầu phụ) — **chưa có lệnh giao việc**
- Giao việc hiện có = thêm thành viên vào công việc (`WorkTasks.cs:568`), không gắn khối lượng, đơn giá, tổ đội hay hợp đồng thầu phụ. Không có "phiếu giao khoán" / work order.
- Gói thầu phụ (`App/Subcontracts/WorkPackages.cs`) dừng ở RFQ / hợp đồng – xem `contract-process.md`.

### C6. Báo cáo hiện trường (nhật ký, khối lượng / % hoàn thành)
- Nhật ký: tạo / gửi `ops.diary.manage` (`Construction.cs:571,609`), một nhật ký mỗi ngày (`DUPLICATE_DIARY`, `:579,599`); xác nhận / trả lại `ops.diary.confirm` (`:625,639`), bốn mắt (`FOUR_EYES`, `:629`).
- Báo cáo tiến độ: tạo `ops.diary.manage` (`:401-403`), gửi (`:428`, báo GĐ dự án). Chỉ hạng mục lá, đang dùng; không chồng báo cáo chờ (`PROGRESS_PENDING`) (`:505-530`).
  Dữ liệu gồm khối lượng và % (`:33-35`).

### C7. Cập nhật tiến độ (xác nhận)
- Xác nhận: `ops.progress.verify` (`Construction.cs:445-447`); người báo cáo không tự xác nhận (`FOUR_EYES`, `:449`); không giảm % (`PROGRESS_REGRESSION`, `:458`); không lùi ngày (`PROGRESS_OUT_OF_ORDER`, `:460`).
- Cập nhật: ngày bắt đầu / kết thúc thực tế WBS, tính lại tiến độ cha và dự án (`:466-467`), đồng bộ WBS → công việc Gantt (`:469-471`), phát sự kiện tiến độ. Từ chối cần lý do, bốn mắt (`:478-492`).
- Ảnh hưởng: so sánh khối lượng nghiệm thu với khối lượng hiện trường (`ACCEPTANCE_EXCEEDS_SITE_QUANTITY`, BAD-002 – `acceptance-settlement-process.md`); EAC/CPI (`cost-control-process.md`).

### C8. Phân tích chậm tiến độ
- Có: dự báo ngày hoàn thành và cờ `ForecastLate` theo CPM (`Gantt.cs:202-226,300`); so sánh WBS với baseline (`WbsBuilder.cs:624`); vấn đề hiện trường (`App/Construction/FieldIssues.cs`).
- Chưa có: nguyên nhân chậm theo danh mục, phân tích trách nhiệm (chủ đầu tư / nhà thầu / bất khả kháng), SPI theo giá trị thu được trên khối lượng, đề xuất gia hạn gắn phát sinh hợp đồng.

## 2. Ma trận tóm tắt

| Bước | Tạo (quyền) | Kiểm / xác nhận | Duyệt wf | Có trong hệ thống |
|---|---|---|---|---|
| Tiến độ tổng thể (WBS) | `prj.wbs.manage` | – | không | có |
| Baseline | `prj.wbs.manage` | – | không | có (không duyệt) |
| Gantt / CPM | `prj.task.manage` | – | không | có (ngày lịch) |
| Kế hoạch tuần | – | – | – | **chưa có** |
| Giao việc tổ đội / thầu phụ | – | – | – | **chưa có** (chỉ thành viên công việc) |
| Nhật ký | `ops.diary.manage` | `ops.diary.confirm` (bốn mắt) | không | có |
| Báo cáo tiến độ | `ops.diary.manage` | `ops.progress.verify` (bốn mắt) | không | có |
| Phân tích chậm | – | – | – | một phần (ForecastLate, so baseline) |

## 3. Khoảng trống

| Mã | Mức | Mô tả | Bằng chứng |
|---|---|---|---|
| C-K01 | High | Không có duyệt tiến độ tổng thể / baseline; baseline đặt lại tự do → đo chậm tiến độ không đáng tin. | `WbsBuilder.cs:606-608` |
| C-K02 | High | Chưa có giao việc có khối lượng cho tổ đội / thầu phụ; `ops.ProgressEntry.ContractId` (`mig/V003:1261`) không được mã ứng dụng dùng → không đối chiếu KL thầu phụ với tiến độ. | `Construction.cs:401-403`, `:33-35` |
| C-K03 | Medium | Chưa có kế hoạch tuần / look-ahead và đối chiếu kế hoạch – thực hiện (PPC). | không tìm thấy mã |
| C-K04 | Medium | CPM theo ngày lịch, bỏ qua lịch làm việc đã có. | `Gantt.cs:72-73` |
| C-K05 | Medium | Hai mô hình tiến độ (WBS và Gantt) chỉ đồng bộ một chiều; % công việc Gantt sửa tay không về WBS – cần quy định nguồn chính thức (WBS). | `Construction.cs:469-471`; `WorkTasks.cs:530,549` |
| C-K06 | Medium | Chưa có phân tích nguyên nhân / trách nhiệm chậm và liên kết gia hạn hợp đồng. | không tìm thấy mã |
| C-K07 | Low | Bốn mắt khi xác nhận tiến độ / nhật ký là cứng trong mã, không cấu hình cấp xác nhận theo dự án. | `Construction.cs:449,629` |
