# 19 – Nhật ký triển khai

## Đợt 1 – Toàn vẹn số liệu (H-01…H-08, M-01…M-22)

Căn cứ: `00_DISCOVERY_REPORT.md` (danh sách lỗi hợp nhất và Q1–Q6 đã được duyệt). 10 nhóm sửa chạy song song, mỗi nhóm trên nhánh riêng,
mỗi lỗi có test **thất bại trước khi sửa và đạt sau khi sửa** ở cả chế độ SQL Server thường và chế độ SQL 2014 (`CONBASE_TEST_SQLCOMPAT=legacy`).
Chi tiết thiết kế, test case và rủi ro của từng nhóm nằm ở `changelog/D1-01.md` … `changelog/D1-10.md`.

### Quyết định nghiệp vụ áp dụng (đã duyệt)

| Mã | Quyết định | Nơi áp dụng |
|---|---|---|
| Q1 | Không cho HOÀN THÀNH/ĐÓNG dự án khi còn nghiệm thu, đề nghị thanh toán, NCR, quyết toán đang mở. Nghiệm thu lập trước khi TẠM DỪNG vẫn được trình/duyệt. | D1-01, D1-02 |
| Q2 | Nghiệm thu vượt khối lượng hiện trường đã xác nhận bị chặn mặc định; cho phép khi có lý do + người duyệt thứ hai (cấu hình theo dự án). | D1-02 |
| Q3 | QC CONDITIONAL được xuất dùng, ghi điều kiện; FAIL khóa tồn, chỉ chuyển kho cách ly hoặc trả NCC. | D1-06 |
| Q4 | Gốc vay và chứng từ thuế không bao giờ là chi phí dự án. | D1-09 |
| Q5 | Bỏ tỷ lệ điền sẵn 6,5/5,5/8 %; bắt buộc chọn mẫu tổng hợp của doanh nghiệp. VAT kịch bản giá dự thầu không còn điền sẵn 8 %. | D1-08, gộp |
| Q6 | Hàng hoàn trả từ công trường ghi theo giá xuất ban đầu của dự án. | D1-06 |

### Thay đổi theo nhóm

| Nhóm | Lỗi | Nội dung chính | Migration |
|---|---|---|---|
| D1-01 | H-01, M-09 | Hủy/tạm dừng dự án hủy luồng duyệt kích hoạt đang chờ; handler kích hoạt chỉ chuyển PLANNING→ACTIVE; chặn hoàn thành/đóng khi còn chứng từ mở (`PROJECT_HAS_OPEN_ITEMS`). | – |
| D1-02 | H-08, M-07, M-08 | Chặn nghiệm thu theo trạng thái dự án; kiểm tra lại BOQ khi trình/duyệt dưới khóa; chặn vượt khối lượng hiện trường, ngoại lệ có lý do + người duyệt thứ hai; API chính sách theo dự án. | V102 |
| D1-03 | M-10, M-11, M-20, M-04 (thiết bị) | WBS ngừng dùng không tính tiến độ; báo cáo tiến độ phải khớp BOQ của WBS; tính đơn giá ngày thiết bị; điều động tương lai ở trạng thái PLANNED; chặn chi phí máy vào WBS đã quyết toán. | V103 |
| D1-04 | H-02, H-03, M-22 | EAC theo nhóm cam kết (không cộng trùng); ngân sách từ dự toán tách VL/NC/M theo mã CBS; chặn vượt ngân sách tính cả cam kết HĐ/VO. | – |
| D1-05 | H-06, M-02, M-03, M-06 | Hóa đơn không theo PO phải gắn phiếu nhập hoặc xác nhận chi phí trực tiếp; quyết toán đơn hàng điều chỉnh cam kết + chênh lệch giá (nguồn `PO_SETTLEMENT`); không chi vượt giá trị hàng đã nhận. | V104 |
| D1-06 | H-04, M-21, Q6, CX-02 | Khóa tồn hàng QC không đạt (`QcHoldQuantity`), kho cách ly, trạng thái CONDITIONAL; hoàn trả theo giá xuất của dự án; kiểm kê chỉ đóng băng vật tư chênh lệch; kiểm tra serial sau khóa kho. | V105 |
| D1-07 | H-07, M-14, B6, B10 | Nhập Excel làm tròn 6/4 chữ số và cảnh báo theo dòng; phiên bản dự toán + SUPERSEDED + `ESTIMATE_VERSION_OUTDATED`; nhãn xuất; BOQ đổi đồng thời trả 409. | V106 (sửa dữ liệu) |
| D1-08 | M-01, M-12, M-13, M-15, M-16, B11 | Quy đổi đơn vị định mức; hao phí tính ở server; chỉ dùng định mức đã ban hành, bộ giá còn hiệu lực; phân loại VL/NC/M nhất quán; bỏ tỷ lệ điền sẵn. | – |
| D1-09 | M-17, M-18, M-05, M-04 (nhân công) | Số lẻ theo loại tiền trên phiếu thu/chi; chống gửi trùng bằng `Idempotency-Key`; gốc vay/thuế không phân bổ dự án, thêm loại lãi vay; chặn trùng chi phí nhân công. | V107 |
| D1-10 | H-05, M-19, A B-04, A B-06 | Nhật ký kiểm toán lọc theo phạm vi dữ liệu (thêm ProjectId); số chứng từ theo ngày chứng từ; đồng bộ cơ hội ↔ gói thầu; Outbox claim có khóa + lease. | V108 |

### Thay đổi khi gộp (người tổng hợp)

- Đánh số lại migration của 10 nhánh thành dãy liên tục **V102 – V108** (kèm rollback cùng số trong `database/rollback/`). Kiểm tra lại toàn bộ tham chiếu số cũ
  trong rollback (`DELETE dbo.SchemaVersion WHERE Version = …`), comment migration và changelog.
- **Lỗi tương tác D1-04 × D1-05 (phát hiện khi gộp)**: dòng `PO_SETTLEMENT` không vào nhóm cam kết của dòng đơn hàng nên EAC bị trừ hai lần
  (ví dụ test: đơn 10.000.000, quyết toán 9.200.000 → EAC 8.900.000). Sửa: dòng quyết toán có dòng PO vào nhóm vật tư của dòng đó, dòng không có dòng PO vào nhóm
  của đơn; nhóm có cam kết âm tính phần còn lại = min(cam kết − thực hiện, 0). Test: `ProcurementCostIntegrityTests.M02_M06…` (EAC = 9.200.000 trước và sau khi xuất kho),
  `Unit.CostControlEacTests` (2 case mới).
- `TenderIntelTabs.tsx`: bỏ VAT điền sẵn 8 % trong kịch bản giá dự thầu, bắt buộc nhập (Q5 – không ghi cứng thuế suất).
- `database/checks/V106__estimate_versions.preview.sql`: truy vấn chỉ đọc liệt kê dự toán sẽ bị đánh lại phiên bản / chuyển SUPERSEDED, chạy trước khi triển khai lên CSDL thật.
- Hướng dẫn cài đặt WS2016/SQL 2014: số migration 101 → 108 cho gói từ Đợt 1.

### Kết quả kiểm thử (mã cuối cùng sau khi gộp)

| Bộ test | Chế độ | Kết quả |
|---|---|---|
| Backend `tests/Conbase.Tests` (unit + tích hợp qua API thật, mỗi lượt một CSDL mới) | SQL Server thường | **1283 / 1283 đạt**, 0 bỏ qua (9 phút 50 giây) |
| Backend `tests/Conbase.Tests` | `CONBASE_TEST_SQLCOMPAT=legacy` (SQL 2014, chặn cú pháp 2016+) | **1283 / 1283 đạt**, 0 bỏ qua (9 phút 51 giây) |
| Web `npx tsc --noEmit` | – | 0 lỗi |
| Web Vitest | – | **675 / 675 đạt** (91 tệp) |

Chưa chạy: E2E Playwright toàn bộ, mô phỏng 10 dự án với mã Đợt 1, kiểm thử trên SQL Server 2014 thật (máy demo). Các mục này làm khi đóng gói bản cài mới.

### Triển khai lên CSDL thật

1. Sao lưu đầy đủ CSDL.
2. Chạy `database/checks/V106__estimate_versions.preview.sql`, gửi danh sách cho người phụ trách dự toán xác nhận.
3. Triển khai gói mới (migration V102 – V108 chạy tự động bằng tài khoản migration).
4. Rollback: chạy file `database/rollback/V10x__*.down.sql` theo thứ tự ngược (V108 → V102) bằng tài khoản migration, rồi triển khai lại gói trước.
   Rollback V103 và V105 từ chối chạy khi đã có dữ liệu nghiệp vụ mới phụ thuộc (dòng chi phí đơn giá ngày; tồn đang khóa QC / kho cách ly). Rollback V104 giữ dòng sổ
   `PO_SETTLEMENT` (đối soát PO sẽ lệch đúng bằng phần điều chỉnh) và mất liên kết hóa đơn ↔ phiếu nhập. Xem comment đầu từng file.

Rủi ro còn lại: `18_RISK_REGISTER.md`.

## Đợt 2 – Liên thông chuỗi giá trị (M-04, M-08, M-09, M-20 + khoảng trống B, E)

Migration: V109–V113 (mỗi bản có rollback trong `database/rollback/`). Quyết định nghiệp vụ: D2-1…D2-5 (BAD-007…BAD-011 trong `docs/conbase-architecture-governance/06-decisions/decision-log.md`), chủ sản phẩm xác nhận 21/12/2026.

### Thay đổi theo nhóm
| Nhóm | Phạm vi | Nội dung chính | Migration |
|---|---|---|---|
| W2-01 | Chi phí thiết bị | Bảo dưỡng hoàn thành ghi chi phí vào dự án được điều động (D2-2); chặn RENTAL trùng đơn giá ngày, FUEL trùng chắc chắn (D2-5); WBS / mã chi phí tùy chọn; job chốt đơn giá ngày đến cuối tháng trước | V109 |
| W2-02 | Chi phí nhân công | Cổng WBS đã quyết toán, dự án đóng / hủy (D2-3); lô nhân công có dòng WBS / CBS; đối chiếu công – tiền | – |
| W2-03 | Sổ chi phí mua hàng | Dòng quyết toán đơn hàng kế thừa phân bổ WBS / CBS của đơn; hàng giao thẳng vào chi phí thực hiện khi quyết toán | V110 |
| W2-04 | Kho | Đề nghị cấp vật tư từ kho (mở rộng phiếu yêu cầu vật tư): giữ chỗ tồn, xuất theo dòng đề nghị, cảnh báo định mức; khóa kho theo thứ tự Id khi điều chuyển (BUG-05) | V111 |
| W2-05 | Chất lượng → nghiệm thu | Chính sách OFF / WARN / BLOCK theo dự án (D2-1); gợi ý KL từ hiện trường; đối chiếu tiến độ – nghiệm thu | V112 |
| W2-06 | Q1–Q3 phần còn lại | Danh sách chứng từ mở khi đóng dự án; nút cách ly / trả NCC; cờ phiên bản dự toán trên ngân sách; script rà soát dữ liệu cũ | – |
| W2-07 | Tài chính / dự toán | Lãi vay → vai trò INTEREST_EXPENSE (D2-4); ngoại tệ theo số lẻ của tiền tệ; bắt buộc mẫu tổng hợp kinh phí; ngân sách từ dự toán đã bị thay thế bị chặn | – |
| W2-08 | Tiến độ / hiện trường | Đồng bộ một chiều WBS → công việc lá; thiết bị trong nhật ký công trường | V113 |

### Thay đổi khi gộp (người tổng hợp)
- Đánh lại số migration liền nhau V109–V113 (các nhóm nhận dải số riêng), sửa tham chiếu trong rollback, chú thích và changelog.
- Chặn chi phí thiết bị nhập tay vào dự án CLOSED / CANCELLED (`PROJECT_NOT_OPEN`) – rủi ro W2-02 mục 1, BAD-017; test mới trong `EquipmentCostChainTests`.
- V113: thêm chỉ mục cho khóa ngoại `ops.SiteDiaryEquipment.AssignmentId` (phát hiện bởi `SchemaGuardTests`); số bảng 382 → 383.
- `BudgetSourceEstimateTests` (W2-06) dùng mẫu tổng hợp kinh phí (yêu cầu mới của W2-07).
- Đính chính D1-06: rollback V105 xóa dòng SchemaVersion 105 (tài liệu ghi nhầm 112).

### Kết quả kiểm thử
| Kiểm tra | Kết quả |
|---|---|
| Backend, chế độ thường (trước 2 sửa khi gộp) | 1316/1318 PASS – 2 lỗi do gộp: `SchemaGuardTests` (số bảng, chỉ mục FK), `BudgetSourceEstimateTests` (thiếu mẫu tổng hợp) |
| Backend, chế độ SQL 2014 legacy (trước 2 sửa) | 1316/1318 PASS – cùng 2 lỗi |
| Hai lớp test lỗi sau khi sửa | PASS ở cả hai chế độ (8/8 thường; 10/10 legacy kèm `SiteScheduleSyncTests`) |
| Web tsc / vitest | 708/708 PASS. **Đính chính:** kiểm tsc lúc đó dùng `tsc -p .` (không kiểm tệp nào). Kiểm lại bằng `tsconfig.app.json` thấy 1 lỗi kiểu trong test `w2InventoryProject.test.tsx`, đã sửa ở commit sau (410d658). |
| Mô phỏng 10 dự án | chưa chạy lại (xem `docs/conbase-architecture-governance/08-validation/cross-module-validation.md` V-11) |

### Triển khai
Như Đợt 1: `deploy.ps1` có sao lưu trước; migration V109–V113 chạy tự động. Rollback theo thứ tự ngược V113 → V109 bằng tài khoản migration. Dữ liệu cũ: lãi vay đã ghi 811, lô nhân công / chi phí thiết bị chưa phân bổ WBS giữ nguyên (xử lý thủ công theo changelog W2-01, W2-02, W2-07).

## Đợt 2b, 3, 4, 5 (21/12/2026)

| Nhóm | Nội dung | Migration | Changelog |
|---|---|---|---|
| D3-01 | Trung tâm quy trình nghiệp vụ (bản đồ, bước, truy vết chứng từ) – chỉ đọc, số liệu từ bảng thật | – | `changelog/D3-01.md` |
| D4-01 | Dự toán: biến đầu vào tổng mức đầu tư, hao hụt vật liệu, tính giá ca máy / nhân công, chi phí chung vào ngân sách theo WBS | V114, V115 | `changelog/D4-01.md` |
| W2b-A | BAD-018 thiết bị chặn đóng dự án; BAD-019 NCR có WBS; BAD-020 điều động có WBS; BAD-025 đối chiếu theo BOQ hợp đồng doanh thu | V116, V117 | `changelog/W2b-A.md` |
| W2b-B | BAD-021 giao thẳng ghi chi phí khi công trường xác nhận; BAD-022 chênh lệch giá chia tồn/đã xuất; BAD-023 báo thiếu hàng giữ chỗ; AQ-04-01 đối chiếu 3 bên | V118 | `changelog/W2b-B.md` |
| D5-01 | Cấu hình doanh nghiệp: loại hình + gói (xem trước rồi áp, chỉ thêm), bật/tắt phân hệ (403 MODULE_DISABLED, không mất dữ liệu), vai trò mẫu | – | `changelog/D5-01.md` |
| D6-01 | Kiểm lại 4 lỗi vòng đời dự án – đã sửa ở Đợt 1, không đổi mã | – | `changelog/D6-01.md` |

### Thay đổi khi gộp (người tổng hợp)
- Đánh lại số migration liền nhau: W2b-A V117→V116, V118→V117; W2b-B V119→V118 (tên tệp, rollback, mã THROW, dòng SchemaVersion, chú thích, changelog).
- Sửa lỗi kiểu TypeScript sót của D4-01 (agent kiểm bằng `tsc -p .` – không kiểm tệp nào).
- `SchemaGuardTests`: số bảng 386 (V114 +1, V115 +2).

### Kết quả kiểm thử
| Kiểm tra | Kết quả |
|---|---|
| Backend toàn bộ sau Đợt 2b/3/4 – thường | 1345/1345 PASS |
| Backend toàn bộ sau Đợt 2b/3/4 – SQL 2014 legacy | 1345/1345 PASS |
| Backend toàn bộ sau gộp Đợt 5 – thường / SQL 2014 legacy | 1357/1357 PASS / 1357/1357 PASS |
| Web `tsc -p tsconfig.app.json` / `tsconfig.node.json` | 0 lỗi / 0 lỗi |
| Web vitest (sau Đợt 5) | 738/738 PASS |

### Triển khai
Migration V114–V118 chạy tự động khi deploy (sao lưu trước). Rollback theo thứ tự ngược V118 → V114 bằng tài khoản migration; mỗi rollback
từ chối chạy nếu sẽ làm mất dữ liệu người dùng đã nhập. D5-01 không có migration; quyền mới `core.config.manage` được đồng bộ khi khởi động.

## Đợt 7 – Hợp nhất tập đoàn, trường tùy chỉnh, nhãn trạng thái (D7-01)

| Nội dung | Migration | Changelog |
|---|---|---|
| `/api/group`: hợp nhất chỉ đọc theo công ty được gán + quyền `grp.consolidation.view`; khác tiền hạch toán → 422 `GROUP_CURRENCY_MISMATCH`; loại trừ nội bộ qua `core.Partner.LinkedCompanyId` | V119 | `changelog/D7-01.md` |
| Trường tùy chỉnh (`core.CustomFieldDefinition` / `core.CustomFieldValue`, cột có kiểu) cho 5 loại đối tượng | V120 | `changelog/D7-01.md` |
| Nhãn trạng thái theo tenant (chỉ đổi chữ hiển thị, không đổi CHECK) | – | `changelog/D7-01.md` |

Mẫu in theo tenant: chưa làm. Báo cáo hợp nhất là số liệu quản trị, không phải BCTC hợp nhất – cần xác minh căn cứ nếu dùng cho mục đích pháp lý.

### Kết quả kiểm thử (mã sau gộp Đợt 7)
| Kiểm tra | Kết quả |
|---|---|
| Backend toàn bộ – thường / SQL 2014 legacy | 1364/1364 PASS / 1364/1364 PASS |
| Web `tsc -p tsconfig.app.json` / vitest | 0 lỗi / 745/745 PASS |
| Mô phỏng 10 dự án (CSDL mới, legacy, mã trước Đợt 7) | 10/10 chạy hết – xem `08-validation/cross-module-validation.md` V-11 |

Rollback: V120 → V119 bằng tài khoản migration; từ chối nếu đã có định nghĩa trường tùy chỉnh / đối tác gắn công ty liên kết.

## D4-02 – Dự toán quy mô 100.000 dòng (BAD-026)

| Nội dung | Migration | Changelog |
|---|---|---|
| Index phân trang bảng dự toán `IX_est_BoqItem_Sheet (BoqId, SortOrder, ItemNo, Id) INCLUDE (ItemType, Amount)` | V121 | `changelog/D4-02.md` |
| Lưu/tính lại giá/duyệt chạy theo tập (set-based), snapshot qua `SqlBulkCopy` vào bảng tạm (thay chia khúc OPENJSON/XML) | – | `changelog/D4-02.md` |
| Đọc bảng theo trang 20.000 dòng; xuất Excel đọc đủ mọi trang (trước đây dừng ở 50.000 dòng – lỗi) | – | `changelog/D4-02.md` |
| `Database:CommandTimeoutSeconds` trước đây được đọc nhưng không áp dụng; nay áp cho mọi lệnh Dapper không tự đặt timeout (mặc định vẫn 30 giây) | – | `18_RISK_REGISTER.md` R-D402-3 |

Thời gian ở 100.000 dòng (trước → sau, theo báo cáo của agent, đo trên container phát triển): lưu 64 → 14 s; đọc theo trang 13 → 2 s;
tính lại giá 47 → 6,5 s; duyệt 18 → 5,6 s; tạo dự toán 36 → 17,7 s (SQL 2014 legacy 93 → 17,7 s).
Rủi ro còn lại (nén phản hồi ~46–50 MB, timeout proxy ≥120 s, khóa leo thang/RCSI, giới hạn nhập 5.000 dòng/lô, cấu hình máy chủ): `18_RISK_REGISTER.md` R-D402-1…7 – các mục đổi cấu hình máy chủ cần phê duyệt.

### Kết quả kiểm thử (mã sau gộp D4-02)
| Kiểm tra | Kết quả |
|---|---|
| Backend toàn bộ – thường / SQL 2014 legacy | 1363 PASS, 1 FAIL, 1 skip (cả hai chế độ) – lỗi là test kiểm index còn kỳ vọng khóa cũ của `IX_est_BoqItem_Sheet`; đã sửa kỳ vọng theo V121 |
| Nhóm test liên quan sau sửa (WorkflowConcurrency, SchemaGuard, SqlCompat, Estimate*, Boq*, ApiSurface) – thường / legacy | 127/127 PASS (1 skip = test quy mô bật bằng cờ) / 127/127 PASS |
| Test quy mô 100.000 dòng `EstimateScaleTests` (`CONBASE_SCALE_TEST=1`), SQL 2014 legacy | PASS (2,4 phút) |
| Web `tsc -p tsconfig.app.json` / vitest | 0 lỗi / 748/748 PASS |

Rollback: V121 bằng tài khoản migration (xóa index mới, tạo lại index cũ); không ảnh hưởng dữ liệu.

## Đợt 6 – Sửa lỗi P12/P26/P33, vòng đời dự án, tổ đội & chấm công, ITP/điểm dừng, nén phản hồi (BAD-027…032)

| Agent | Nội dung | Migration | Quyết định | Changelog |
|---|---|---|---|---|
| D6-02 | Bút toán nghiệm thu mang mã chi phí của dòng BOQ (HĐ/phát sinh/quyết toán chỉ khi mọi dòng cùng mã); khóa quyết toán WBS chặn **mọi** nguồn chi phí (bỏ danh sách SettlementGated – nay chặn cả phiếu chi, khấu hao, quyết toán PO, giao thẳng); mọi lần trình duyệt lưu chi nhánh trên `wf.WorkflowInstance.BranchId` | V122 | BAD-027, 028, 029 | `changelog/D6-02.md` |
| D6-03 | Yêu cầu thay đổi (Change Request) duyệt qua wf, baseline tiến độ có trạng thái duyệt + baseline hiện hành, so sánh lệch tiến độ, kế hoạch tuần; điều kiện đóng dự án cấu hình được (3 điều kiện mới mặc định tắt); checklist hoàn công + bàn giao gắn phê duyệt cổng khách hàng | V123, V124 | BAD-030 (4) | `changelog/D6-03.md` |
| D6-04 | Ca, tổ đội, thành viên, chấm công hiện trường (duyệt qua wf); giao việc trên công việc dự án; `acceptance.quantityCap` theo HĐ thầu phụ (mặc định WARN); chi phí nhân công khoán từ chấm công (mặc định tắt) | V125, V126 | BAD-030 (1), (2) | `changelog/D6-04.md` |
| D6-05 | Kế hoạch ITP + điểm dừng; `quality.itpEnforcement` (mặc định WARN) cảnh báo/chặn nghiệm thu; CPM dùng chung theo lịch làm việc cho Gantt và 4D; mẫu dashboard theo vai trò QS / vật tư / kỹ thuật | V127 | BAD-030 (3) | `changelog/D6-05.md` |
| D6-06 | Nén phản hồi brotli/gzip trong ứng dụng (tắt được bằng `ResponseCompression:Enabled`), không nén `/api/auth`, `/api/portal`, `/api/client-portal` | – | BAD-032 | `changelog/D6-06.md` |

Thay đổi hành vi người dùng sẽ thấy:
- Độ trôi (float) trên Gantt và 4D nay tính bằng **ngày làm việc** theo lịch công ty (mặc định thứ Hai–thứ Sáu), trước đây là ngày lịch – cùng một tiến độ có thể hiện float nhỏ hơn.
- Khóa quyết toán WBS nay chặn cả phiếu chi phân bổ dự án, khấu hao, quyết toán PO có chênh lệch dương; chạy khấu hao toàn công ty hoặc quyết toán PO bị từ chối cả lô nếu một dự án trong đó đã quyết toán.
- HĐ chi phí mà mọi dòng cùng một mã chi phí nay ghi mã đó vào bút toán COMMITTED → dự án đặt `BudgetOverrunRule = BLOCK` sẽ kiểm ngân sách theo mã này (mặc định `NONE` không đổi).
- Bút toán lịch sử, yêu cầu duyệt đang chờ, baseline cũ (chuyển thành APPROVED, bản mới nhất là hiện hành) không bị tính lại.

Việc quản trị cần làm trên tenant đang chạy (vai trò mẫu chỉ áp khi tạo tenant mới):
- Cấp `rpt.report.view` cho vai trò QS, WAREHOUSE, SITE_ENGINEER nếu muốn họ xem dashboard theo vai trò.
- Cấp quyền mới `prj.change.manage`, `prj.closeout.manage`, `ops.crew.manage`, `ops.attendance.manage`, quyền ITP cho các vai trò phù hợp.

Cần xác minh căn cứ (chưa đặt sẵn giá trị):
- Thành phần hồ sơ hoàn công, thời hạn bảo hành tối thiểu theo loại/cấp công trình (Luật Xây dựng, nghị định hiện hành về quản lý chất lượng công trình) – công ty tự nhập.
- Dữ liệu cá nhân thành viên tổ đội (Nghị định 13/2023/NĐ-CP về bảo vệ dữ liệu cá nhân) – hiện chỉ lưu tối thiểu, không bắt buộc CCCD.

Việc còn tồn (chưa duyệt, không làm):
- WBS của bút toán HĐ/phát sinh/quyết toán khi HĐ chưa phân bổ vẫn "chưa phân bổ" (G-2).
- Change Request chỉ áp ngày + trọng số (WBS không có cột khối lượng); khối lượng/giá trị lưu làm căn cứ.
- Mã lỗi đóng dự án: chỉ điều kiện cũ chặn → `PROJECT_HAS_OPEN_ITEMS` (giữ tương thích); có điều kiện mới chặn → `PROJECT_CLOSE_BLOCKED`.

### Kết quả kiểm thử (mã sau gộp D6-02…D6-06)
| Kiểm tra | Kết quả |
|---|---|
| Backend toàn bộ – thường | 1403 PASS, 0 FAIL, 1 skip |
| Backend toàn bộ – SQL 2014 legacy | 1403 PASS, 0 FAIL, 1 skip |
| Nhóm test liên quan (SchemaGuard, ModuleCatalog, PermissionNaming, Acceptance*, SiteCrew*, Itp*, HoldPoint*, Cpm*, Gantt*, RoleDashboard*, ProjectLifecycle*, Dot6*, SqlCompat, CostSettlement*, Workflow*) – thường / legacy | 186/186 / 186/186 PASS |
| Web `tsc -p tsconfig.app.json` / vitest | 0 lỗi / 776/776 PASS |

Rollback: V122…V127 có file `.down.sql`; mỗi file từ chối chạy (THROW 50122…50127) khi đã có dữ liệu nghiệp vụ mới để không làm mất dữ liệu.
