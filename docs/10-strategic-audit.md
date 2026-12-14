# 10 – Audit kiến trúc & dữ liệu cho 9 năng lực chiến lược (Giai đoạn S0)

> Phạm vi: đối chiếu yêu cầu “CONBASE – Advanced Construction Intelligence Ecosystem” với **mã nguồn và CSDL thực tế** sau giai đoạn 8
> (commit `4e1d83d`). Để không nhầm với giai đoạn 0–8 đã xong, các giai đoạn mới được đánh số **S0–S9**.
> Mọi khẳng định dưới đây được kiểm tra bằng cách đọc migration, service, repository, controller và trang web – không suy đoán.

Phương pháp kiểm kê:
- 183 bảng lấy từ `V002`, `V008`, `V009` (`CREATE TABLE`), sau đó dò từng bảng trong `src/**/*.cs` để biết bảng nào **có nghiệp vụ dùng** và bảng nào **chỉ có schema**.
- Liệt kê phương thức public của từng service ứng dụng, controller, trang web, view báo cáo `rpt.vw_*`, sự kiện nghiệp vụ và công cụ AI đã đăng ký.
- Giấy phép thư viện BIM/tài liệu kiểm tra trực tiếp trên npm registry và NuGet (ngày 14/12/2026).

---

## 1. Những gì CONBASE đã có (tái sử dụng, không xây lại)

### 1.1 Ma trận module hiện có

Ký hiệu: ✅ hoàn chỉnh (CSDL + API + UI + test) · 🟡 có nhưng thiếu nghiệp vụ cho năng lực mới · ⬜ chỉ có schema, chưa có nghiệp vụ · ❌ chưa có.

| Module | Trạng thái | Bằng chứng (bảng / service) | Dùng cho năng lực |
|---|---|---|---|
| CRM | ✅ | `crm.Opportunity`, `crm.Activity`; `Sales/Crm.cs` | Tender, Benchmark |
| Hồ sơ năng lực | ⬜ | `crm.CapabilityProfile` không có service | Tender (Bid/No-Bid) |
| Đấu thầu | ✅ cơ bản | `tnd.TenderPackage/TenderTask/PriceRevision/Competitor`; `Sales/Tenders.cs` (giá dự thầu qua duyệt, mở thầu, kết quả) | Tender |
| BOQ / dự toán / mã chi phí | ✅ | `est.Boq/BoqItem/Estimate/EstimateLine/CostCode` (CostElement), có phiên bản & khóa | Tender, Cost, Digital Twin 5D |
| Dự án, WBS, tiến độ | ✅ | `prj.WbsItem` (kế hoạch/thực tế, trọng số), `ops.ProgressEntry` có **xác nhận 4 mắt**; % dự án tính từ lá WBS | Digital Twin 4D, Cost (EV), Cashflow, Client Portal |
| Giai đoạn, phụ thuộc, mốc dự án | ⬜ | `prj.Phase`, `prj.WbsDependency`, `prj.Milestone` không có service | 4D (đường găng), Contract milestones, Client Portal |
| Công việc / rủi ro dự án | 🟡 | `prj.ProjectTask` (sự kiện `Task.Overdue`), `prj.Risk` | Field tasks, Risk |
| Hiện trường | ✅ | `ops.SiteDiary` (+ nhân lực theo NTP), xác nhận nhật ký; `QualityInspection`, `NonConformance`, `SafetyRecord`, `Incident` | Field |
| Ảnh hiện trường | ⬜ | `ops.SitePhoto` (GPS, WBS, nhật ký, sự cố) không có service | Field, Client Portal |
| Mua hàng, RFQ niêm phong | ✅ | `pur.*` (trừ `PurchasePlan`, `Delivery` ⬜) | Cost, Cashflow, Carbon |
| Nhà cung cấp / cổng NCC | ✅ | `sup.*`, người dùng `SUPPLIER/SUBCONTRACTOR`, `/portal` | Benchmark NCC; **mẫu cách ly** cho Client Portal |
| Đánh giá đối tác | ⬜ | `core.PartnerEvaluation`, `sub.Violation`, `sub.WarrantyClaim` không có service | Benchmark NCC/NTP |
| Hợp đồng, phụ lục, phát sinh, bảo lãnh | ✅ | `ctr.Contract/Appendix/PaymentTerm/Guarantee/Variation`; sự kiện `Contract.Expiring` | Contract & Claim, Cashflow |
| Kho | ✅ | `inv.*` (trừ `Serial` ⬜); xuất kho → INCURRED | Cost, Carbon (vật liệu) |
| Thiết bị | ✅ | `eqp.Assignment/Maintenance/UsageLog` (**có `FuelLiters`**), `OperatingCost` → INCURRED | Carbon Scope 1, Cost |
| Nghiệm thu & hồ sơ thanh toán | ✅ | `acp.*` theo đơn giá HĐ → INCURRED (chi phí/doanh thu) | Cost, Cashflow, Client Portal |
| Công nợ, ngân hàng, kế hoạch chi tuần | ✅ | `fin.Payable/Receivable` (DueDate, OpenAmount), `pay.*`, xác nhận chi bởi người thứ hai | Cashflow |
| Hóa đơn bán ra | ⬜ | `fin.ArInvoice` không có service | Cashflow (thu) |
| Ngân sách & dự báo | ✅ | `fin.Budget` có phiên bản; `fin.CostForecast` (ETC theo mã chi phí); báo cáo `CostReport` (Budget/Committed/Incurred/Settled/EAC/Variance) | Cost |
| **Sổ chi phí dự án (một nguồn)** | ✅ | `fin.ProjectLedger` COMMITTED/INCURRED/SETTLED, `SourceType/SourceId/SourceLineId`, đảo bút toán, kỳ kế toán | Cost, Cashflow, Benchmark, 5D |
| Nhân công (HrOnline) | ✅ | `fin.LaborCostImport`, `core.HrEmployee` | Cost |
| Tài liệu | ✅ | `doc.Document/Version/Link/Access` (mức mật), lưu tệp cục bộ ≤ 50 MB | Tender/Contract Reader, Client Portal, BIM |
| Thư mục tài liệu | ⬜ | `doc.Folder` không có service | Document Portal |
| Workflow phê duyệt | ✅ | `wf.*` có phiên bản, SLA, ủy quyền | Client approval, Change order, Claim |
| Báo cáo động & dashboard | ✅ | 10 view `rpt.vw_*` đã kiểm duyệt, user CSDL chỉ-SELECT | Dashboard vai trò |
| AI Gateway + trợ lý | ✅ | đa nhà cung cấp, ngân sách, đề xuất có xác nhận | Mọi năng lực |
| AI OS | ✅ | agent registry, tool/policy engine, sự kiện outbox, workflow tự động, eval, kill switch, chi phí | Lớp trí tuệ chung (Phần XII–XIII) |
| Tri thức AI | 🟡 | `ai.KnowledgeDocument/KnowledgeChunk` – tìm theo từ khóa, chưa có vector | Knowledge Base (Phần XIV) |

### 1.2 Các nền tảng đã đáp ứng sẵn yêu cầu mới

| Yêu cầu trong prompt | Đã có ở đâu |
|---|---|
| “Không cộng trùng PO, phiếu nhập, hóa đơn, thanh toán” | Quy tắc một nguồn trong `fin.ProjectLedger`: PO → COMMITTED; vật tư → INCURRED **khi xuất kho**; hóa đơn có PO **không** ghi thêm (chỉ hóa đơn không có PO mới INCURRED); nghiệm thu → INCURRED; chỉ lệnh chi đã xác nhận → SETTLED. Có kiểm tra đối chiếu `PoReconciled`. |
| Phân biệt đã thanh toán / đã phát sinh | Ba giai đoạn COMMITTED / INCURRED / SETTLED (chưa VAT / chưa VAT / tiền thật gồm VAT). |
| AI theo quyền người dùng, không SQL tùy ý | Trợ lý chạy công cụ với quyền người hỏi; báo cáo chỉ trên `rpt.vw_*`; AI OS không có công cụ SQL. |
| Không tự duyệt / ký / chuyển tiền | Policy engine + đề xuất chờ người; vai trò agent bị cấm quyền `*.approve`, `pay.*` ghi. |
| Event: idempotency, retry, audit | `ai.BusinessEvent` (unique khóa chống trùng), worker thử lại, `ai.ToolExecution` + `core.AuditLog`. |
| Mức tự chủ L1–L5 | Tương ứng `OBSERVE/RECOMMEND/PROPOSE/EXECUTE` + phê duyệt; thiếu cấu hình **theo loại nghiệp vụ** (xem 3.9). |
| Cách ly người dùng bên ngoài | Cổng NCC: `UserType` riêng, controller riêng `/api/portal`, kiểm tra sở hữu từng bản ghi. Client Portal dùng lại mẫu này. |
| Tenant isolation, optimistic concurrency, không xóa vật lý | Mọi repository lọc `TenantId`; `RowVersion`; `IsDeleted` + chặn xóa chứng từ đã phát sinh. |

---

## 2. Năng lực chiến lược: có gì – thiếu gì

| # | Năng lực | Đã có (tái sử dụng) | Cần nâng cấp | Cần xây mới | Độ phức tạp |
|---|---|---|---|---|---|
| 1 | **Digital Twin** | WBS + tiến độ đã xác nhận, BOQ có `WbsItemId`, sổ chi phí theo WBS, NCR/nghiệm thu, tài liệu | `prj.WbsDependency` (đường găng), lưu trữ tệp lớn | Toàn bộ BIM: mô hình, phiên bản, xử lý IFC nền, phần tử, mapping có phiên bản, viewer 3D, 4D, 5D, agent BIM | **Rất cao** |
| 2 | **Cost Intelligence** | Sổ chi phí 3 giai đoạn, ngân sách phiên bản, ETC/EAC theo mã chi phí, `mat.PriceHistory`, nghiệm thu doanh thu | EAC hiện = Incurred + ETC nhập tay → thêm phương pháp EAC có ghi rõ; phân tích theo WBS/NCC/NTP/vật tư; doanh thu dự kiến | EV/PV/AC (chỉ khi WBS có trọng số + kế hoạch + ngân sách theo WBS), ảnh chụp lợi nhuận theo kỳ, phát hiện bất thường có bằng chứng, agent bảo vệ lợi nhuận | Cao |
| 3 | **Tender Intelligence** | Gói thầu, nhiệm vụ, giá dự thầu qua duyệt, đối thủ, BOQ/dự toán, lịch sử giá | Hồ sơ năng lực (⬜), cấu trúc giá dự thầu chi tiết | Đọc hồ sơ mời thầu có trích dẫn trang, checklist yêu cầu, Bid/No-Bid có trọng số cấu hình, kịch bản giá + độ nhạy | Cao |
| 4 | **Contract & Claim** | Hợp đồng, điều khoản thanh toán, bảo lãnh, phát sinh qua duyệt → phụ lục, `TimeImpactDays` | `ctr.Variation` thiếu nguyên nhân chuẩn hóa/bằng chứng; mốc hợp đồng chưa có | Đọc hợp đồng (điều khoản + trang nguồn), nghĩa vụ, mốc, sự kiện hợp đồng, claim nháp + bằng chứng + hạn thông báo | Cao |
| 5 | **Benchmark** | Dữ liệu thật: chi phí theo mã, tiến độ, NCR, nghiệm thu, giá mua, giao hàng | Dự án thiếu thuộc tính chuẩn hóa (diện tích sàn, số tầng, loại, vùng); đánh giá đối tác (⬜) | Định nghĩa chỉ số (công thức, đơn vị, nguồn), quan sát theo kỳ, so sánh có điều kiện tương đồng + n mẫu; đồng ý chia sẻ; benchmark ngành (ẩn danh, k-anonymity) | Trung bình (nội bộ) / Cao (ngành) |
| 6 | **Cashflow** | Công nợ có hạn, điều khoản thanh toán HĐ, kế hoạch chi tuần với số dư ngân hàng, PO, phát sinh | Hóa đơn bán ra (⬜); ngày dự kiến thu theo nghiệm thu | Dự báo theo ngày/tuần/tháng có nguồn từng dòng, kịch bản, funding gap, DSO/DPO, dashboard CEO/CFO, agent tài chính (chỉ đề xuất) | Cao |
| 7 | **Field Intelligence** | Nhật ký, nhân lực, sự cố, NCR, an toàn, tiến độ xác nhận, giao diện di động | `ops.SitePhoto` (⬜), công việc hiện trường (dùng `prj.ProjectTask`) | Issue hợp nhất (loại, vị trí, ảnh trước/sau, nguyên nhân, biện pháp), báo cáo ngày theo khu vực, nháp offline + đồng bộ, giọng nói → văn bản, AI tóm tắt/phân loại | Trung bình–Cao |
| 8 | **Carbon** | Hoạt động thật: xuất kho vật tư, `eqp.UsageLog.FuelLiters` | Đơn vị chuẩn & hệ số quy đổi | Hệ số phát thải có nguồn/năm/phiên bản, bản ghi hoạt động (điện, nước, vận chuyển, chất thải), tính Scope 1/2/3, dashboard, báo cáo ESG nháp | Trung bình |
| 9 | **Client Portal** | Mẫu cổng NCC, tài liệu có mức mật, workflow, tiến độ, nghiệm thu | Thư mục tài liệu (⬜), mốc dự án (⬜) | `UserType = CLIENT`, tổ chức CĐT, quyền theo dự án, **lớp công bố** (chỉ dữ liệu được công bố), bình luận, phê duyệt của CĐT, trợ lý AI chỉ trên dữ liệu công bố | Cao (do bảo mật) |
| X | **Lớp kết nối chung** | AI OS, outbox, eval, chi phí | Sự kiện thiếu `SchemaVersion`, `CorrelationId`, hàng dead-letter riêng; mức tự chủ chưa theo loại nghiệp vụ | Orchestrator đa agent cho câu hỏi tổng hợp có nguồn + thời điểm dữ liệu; Global AI Command; App Launcher; dashboard vai trò | Cao |

---

## 3. Phân tích chi tiết theo năng lực

### 3.1 Digital Twin – lựa chọn công nghệ BIM

| Thư viện | Giấy phép (kiểm tra 14/12/2026) | On-premise | Thương mại hóa proprietary | Ghi chú |
|---|---|---|---|---|
| `web-ifc` 0.0.81 | **MPL-2.0** | ✔ | ✔ – chỉ phải công bố sửa đổi **trong tệp của web-ifc** | Đọc IFC2x3/IFC4 bằng WASM |
| `@thatopen/components` 3.6, `components-front`, `fragments` 3.6 | **MIT** | ✔ | ✔ | Viewer, model tree, section, measure, fragments (định dạng tối ưu trình duyệt) |
| `three` 0.187 | MIT | ✔ | ✔ | Nền render |
| `@xeokit/xeokit-sdk` 2.6 | **AGPL-3.0** (hoặc giấy phép thương mại riêng) | ✔ | ✘ nếu không mua giấy phép – AGPL buộc công bố mã nguồn ứng dụng | Không dùng khi chưa có giấy phép thương mại |
| Autodesk Platform Services Viewer | Dịch vụ đám mây có phí | ✘ (phụ thuộc APS) | ✔ theo điều khoản APS | Không đáp ứng On-Premise |
| xBIM (.NET) `Xbim.Essentials` / `Xbim.Geometry` | CDDL-1.0 | ✔ | ✔ có điều kiện (copyleft mức tệp) | Đọc IFC phía máy chủ .NET; geometry engine phụ thuộc native |

**Đề xuất:** That Open (MIT) + web-ifc (MPL-2.0), không sửa mã web-ifc. Bộ phận pháp chế của xFlow AI cần xác nhận trước khi phát hành.

**Đã triển khai (S5):** web-ifc 0.0.81 (MPL-2.0, nguyên bản) + three 0.187 (MIT); phần đọc dữ liệu ở máy chủ là mã .NET tự viết. Chi tiết ở `THIRD-PARTY-NOTICES.md` và trạng thái S5 bên dưới.

Xử lý mô hình lớn **không chạy trong HTTP request**:
1. Upload IFC vào kho tài liệu (cần nâng giới hạn 50 MB riêng cho BIM và lưu trữ dạng luồng).
2. Tạo `ProcessingJob` và chạy nền.
3. Chuyển IFC → fragments và trích phần tử (GlobalId, loại IFC, tầng, thuộc tính chính) vào CSDL.
4. Trình duyệt tải fragments theo tầng/khu vực.

Trích phần tử phía máy chủ có hai cách:
- **(a) Tiến trình Node chạy web-ifc** – thêm một runtime, phải được chấp thuận vì prompt yêu cầu không đổi stack.
- **(b) Chuyển đổi trong trình duyệt bằng web worker, rồi tải fragments và danh sách phần tử lên** – không đổi stack nhưng giới hạn bởi RAM máy người dùng.

Đề xuất làm (b) trước cho mô hình tới vài trăm MB; xem (a) là quyết định kiến trúc cần duyệt cho mô hình hàng triệu phần tử.

Mapping:
- `BimElement` dùng khóa nội bộ, **GlobalId chỉ là khóa đối chiếu**.
- `BimElementLink(ElementId, EntityName, EntityId, ModelVersionId, ValidFrom/To, CreatedBy)` là quan hệ nhiều–nhiều.
- Khi có phiên bản mô hình mới, mapping được chuyển theo GlobalId; phần tử biến mất được đánh dấu `ORPHANED`, không xóa.

4D/5D không tạo dữ liệu mới:
- Trạng thái lấy từ `ops.ProgressEntry` đã xác nhận.
- Chi phí lấy từ `fin.ProjectLedger` / `est.BoqItem` qua mapping.
- Phân bổ chi phí cho nhiều phần tử **chỉ để hiển thị**, không ghi sổ, nên không thể cộng trùng.

### 3.2 Cost Intelligence

- **Đã có:** Budget, Committed, Incurred, Settled, ETC/EAC theo mã chi phí, Variance và doanh thu 3 giai đoạn.
- **Còn thiếu:**
  - Original/Revised Budget là phiên bản đầu và phiên bản hiện hành của `fin.Budget`, không cần bảng mới.
  - Approved Variation đã có (`ctr.Contract.ApprovedVariationValue`).
  - Accrued Cost: nghĩa vụ đã phát sinh nhưng chưa có chứng từ, ví dụ khối lượng NTP đã xác nhận tiến độ nhưng chưa nghiệm thu. Chỉ được hiển thị là **ước tính** và không ghi sổ.
- **EV:**
  - Công thức: EV = Σ(ngân sách theo WBS lá × % hoàn thành đã xác nhận). PV lấy theo kế hoạch WBS.
  - Chỉ tính được khi ngân sách có `WbsItemId` (`fin.BudgetLine` đã có cột), WBS có ngày kế hoạch và tiến độ đã xác nhận.
  - Thiếu một trong ba thì API trả `null` kèm lý do, **không tính CPI/SPI**.
- **Phát hiện bất thường:**
  - Quy tắc có thể kiểm chứng:
    - giá mua so với `mat.PriceHistory` (trung vị và độ lệch);
    - tiêu hao vật tư so với định mức `est.EstimateLine.NormQuantity`;
    - khoản chi trùng (cùng NCC, số tiền, ngày gần nhau);
    - chi phí vượt ngân sách theo mã;
    - chi phí không có mã chi phí;
    - thanh toán khác nghĩa vụ hợp đồng.
  - Mỗi cảnh báo lưu: số liệu, nguồn (`SourceType/SourceId`), mức chênh, độ tin cậy, mức rủi ro và đề xuất.
  - AI chỉ diễn giải và đề xuất; phát hiện được thực hiện bằng quy tắc, không phải bằng mô hình ngôn ngữ.

### 3.3 Tender & 3.4 Contract Reader – trích xuất có trích dẫn

- **Đọc văn bản:**
  - PDF có lớp văn bản: `UglyToad.PdfPig` (Apache-2.0, cần xác nhận phiên bản ổn định).
  - Word: `DocumentFormat.OpenXml` (MIT, đã kiểm tra).
  - Excel: ClosedXML (đã dùng).
  - PDF scan cần OCR: Tesseract (Apache-2.0) hoặc mô hình có thị giác qua AI Gateway. Phải hiển thị rõ “nội dung OCR”.
- **Lưu kết quả:** mỗi kết quả trích xuất lưu `DocumentVersionId`, trang, đoạn trích nguyên văn, độ tin cậy và trạng thái `AI_EXTRACTED → USER_CONFIRMED / REJECTED`.
- **Kiểm tra máy:** đoạn trích phải xuất hiện nguyên văn trong văn bản trang (chuẩn hóa khoảng trắng); nếu không thì loại bỏ. Đây là kiểm tra cứng chống bịa điều khoản.
- **Chỉ dữ liệu đã xác nhận mới vào nghiệp vụ:** điều khoản/nghĩa vụ/mốc chỉ trở thành dữ liệu nghiệp vụ sau khi người dùng xác nhận. Bản tóm tắt AI không bao giờ là nguồn duy nhất.
- **Claim:** AI chỉ tạo hồ sơ **nháp**. Gửi thông báo pháp lý luôn là thao tác của người có thẩm quyền, không có công cụ nào để AI gửi.

### 3.5 Benchmark

- Benchmark **nội bộ** dùng dữ liệu sẵn có, nhưng `prj.Project` thiếu thuộc tính chuẩn hóa: diện tích sàn, số tầng, loại công trình chuẩn, vùng, loại hợp đồng. Nếu không bổ sung thì không tính được chi phí/m² và không lọc được công trình tương đồng.
- **Ngành**: cần
  - bản ghi đồng ý theo loại dữ liệu (có thể rút lại);
  - tập dữ liệu ẩn danh tách khỏi dữ liệu tenant;
  - ngưỡng tối thiểu n ≥ 5 doanh nghiệp **và** n ≥ 10 công trình mỗi ô, không công bố ô dưới ngưỡng.
  - Với triển khai On-Premise, dữ liệu ngành chỉ có khi khách hàng tự chọn gửi. Đây là quyết định sản phẩm và pháp lý, nên làm sau cùng.

### 3.6 Cashflow

| Thành phần | Nguồn hiện có |
|---|---|
| Thu | `fin.Receivable` (hạn, còn nợ); `ctr.PaymentTerm` (tạm ứng, mốc); dự kiến từ tiến độ × đơn giá HĐ cho phần chưa nghiệm thu (**dữ liệu dự báo**) |
| Chi | `fin.Payable`; `pay.PaymentPlan` đã duyệt; PO đã duyệt chưa có công nợ (theo hạn giao + điều khoản); HĐ NTP; nhân công; chi phí thiết bị |
| Số dư đầu | `pay.BankAccount` + giao dịch đã xác nhận |

Mỗi dòng dự báo phải mang **loại dữ liệu** (`ACTUAL / FORECAST / AI_INFERRED / USER_CONFIRMED`) và nguồn. Kịch bản là phép biến đổi khai báo, ví dụ “thu chậm 30 ngày” hay “vật tư +10%”, áp lên bản dự báo gốc và không ghi sổ.

### 3.7 Field Intelligence

Hiện có 4 loại sự việc tách rời: Incident, NCR, SafetyRecord và ProjectTask. Đề xuất:
- Thêm **Field Issue** làm đầu mối chung (loại, vị trí, ảnh trước/sau, mức độ, hạn, nguyên nhân, biện pháp). Issue liên kết sang NCR/Incident khi cần, không sao chép dữ liệu.
- Bật `ops.SitePhoto`.
- Nháp offline lưu IndexedDB và đồng bộ bằng khóa idempotency của client.
- Giọng nói → văn bản qua nhà cung cấp AI; người lập vẫn phải xác nhận nhật ký.

### 3.8 Carbon

| Nội dung | Thiết kế |
|---|---|
| Công thức | Phát thải = Dữ liệu hoạt động × Hệ số |
| Hệ số phát thải | Do doanh nghiệp nhập kèm nguồn, năm, đơn vị, phiên bản. **Không cài sẵn hệ số tự tạo** |
| Thiếu hệ số | Bản ghi hoạt động ở trạng thái “chưa tính”, không tính bằng 0 |
| Hoạt động tự động | Xuất kho vật tư (Scope 3, vật liệu), nhiên liệu từ nhật ký máy (Scope 1) |
| Hoạt động nhập tay | Điện công trường (Scope 2), vận chuyển, chất thải |
| Trạng thái xác minh | `UNVERIFIED` mặc định; chỉ người có quyền đánh dấu đã xác minh, kèm chứng từ |

### 3.9 Client Portal – rủi ro bảo mật lớn nhất

- **Tách người dùng:** thêm `UserType = CLIENT` và controller `/api/client-portal` riêng. Mọi truy vấn lọc theo `ClientProjectAccess` của tài khoản.
- **Lớp công bố:** API nội bộ chỉ cấp cho `INTERNAL`, nên CĐT không gọi được. Cổng chỉ đọc **bản công bố**:
  - tài liệu được đánh dấu công bố;
  - tiến độ đã xác nhận;
  - ảnh được chọn;
  - mốc;
  - hồ sơ thanh toán **phía doanh thu**.
- **Không bao giờ hiển thị:** giá vốn, biên lợi nhuận, PO, giá NCC, hồ sơ dự thầu.
- **Phê duyệt của CĐT:** đi qua workflow, xác thực lại bằng mật khẩu/OTP khi phê duyệt, và ghi audit.
- **Trợ lý AI cho CĐT:** chỉ có công cụ đọc lớp công bố, không có công cụ nội bộ nào trong danh sách. Test bắt buộc: CĐT đổi `projectId` trên URL → 404.

### 3.10 Lớp kết nối chung

- **Sự kiện:**
  - Thêm `SchemaVersion`, `CorrelationId`, `CausationId` vào `ai.BusinessEvent`.
  - Thêm trạng thái `DEAD_LETTER` sau N lần lỗi và màn hình xử lý lại.
  - Sự kiện mới: `ContractVariation.Approved`, `FieldIssue.Created`, `Acceptance.Approved`, `PaymentOrder.Confirmed`, `BimModel.Processed`.
- **Nguyên tắc cập nhật:** các module “cập nhật” bằng cách **tính lại từ nguồn**, không cộng dồn theo sự kiện. Nhờ vậy sự kiện bị xử lý hai lần không làm sai số liệu.
- **Mức tự chủ theo loại nghiệp vụ:** thêm ma trận `(Agent, ToolCode/BusinessDomain) → mức tối đa` ở cấp tenant, lấy mức thấp hơn giữa agent và ma trận.
- **Orchestrator tổng hợp:** gọi các agent chuyên trách ở chế độ đọc. Mỗi kết luận mang nguồn + `AsOf` + loại dữ liệu; câu trả lời hiển thị “Dữ liệu tại thời điểm …”.

---

## 4. Gap CSDL (đề xuất bảng mới – theo quy ước `schema.PascalCase` của CONBASE)

Mọi bảng mới có `TenantId`, `CompanyId` (khi áp dụng), `ProjectId` (khi áp dụng), `CreatedAt/By`, `UpdatedAt/By`, `IsDeleted`, `RowVersion`. Nhiều bảng trong prompt **đã có tương đương** nên không tạo lại:

| Đề xuất trong prompt | Quyết định |
|---|---|
| ProjectCostCodes / ProjectCostBudgets / ProjectCostTransactions | **Dùng** `est.CostCode`, `fin.Budget/BudgetLine`, `fin.ProjectLedger` |
| ProjectCostForecasts | **Dùng** `fin.CostForecast` (+ cột `Method`) |
| ContractVariations | **Dùng** `ctr.Variation` (+ cột nguyên nhân chuẩn, liên kết bằng chứng) |
| ContractMilestones | **Dùng** `prj.Milestone` (⬜) + `ctr.PaymentTerm`, thêm `ContractId` vào mốc |
| SiteDailyReports / SiteReportResources | **Dùng** `ops.SiteDiary` + `SiteDiaryManpower` (+ thiết bị, khu vực) |
| FieldTasks / FieldIncidents / FieldInspections / FieldMedia | **Dùng** `prj.ProjectTask`, `ops.Incident`, `ops.QualityInspection`, `ops.SitePhoto` |
| ClientPortalUsers | **Dùng** `core.AppUser` (UserType CLIENT) |
| ClientPortalAuditLogs / AI_AgentAuditLogs | **Dùng** `core.AuditLog` |
| AI_Agents / Runs / Tools / Approvals / Actions | **Dùng** `ai.Agent`, `ai.AgentRun`, `ai.Tool`, `ai.ActionProposal`, `ai.ToolExecution` |

Bảng thực sự mới (ước tính ~45, theo giai đoạn):

| Schema | Bảng |
|---|---|
| `bim` (mới) | Model, ModelVersion, ProcessingJob, Element, ElementProperty, ElementLink, Viewpoint |
| `fin` | ProfitSnapshot, CostAnomaly, CashflowForecast, CashflowForecastLine, CashflowScenario |
| `tnd` | TenderDocument, Extraction, Requirement, BidCriterion, BidEvaluation, PricingScenario, PricingScenarioLine |
| `ctr` | Clause, Obligation, ContractEvent, Claim, ClaimEvidence |
| `bmk` (mới) | Definition, Observation, SharingConsent |
| `ops` | FieldIssue, FieldIssuePhoto, SiteDiaryEquipment |
| `esg` (mới) | EmissionFactor, ActivityRecord, EmissionRecord, Target |
| `cli` (mới) | ClientOrganization, ProjectAccess, Publication, Comment, ApprovalRequest |
| `ai` | Insight (kết luận có nguồn/AsOf/loại dữ liệu), DomainAutonomy, KnowledgeEmbedding |

Thêm cột vào bảng hiện có:
- `prj.Project`: GrossFloorArea, Floors, Region, ProjectCategory.
- `ai.BusinessEvent`: SchemaVersion, CorrelationId, CausationId; trạng thái `DEAD_LETTER`.
- `fin.CostForecast`: Method.
- `prj.Milestone`: ContractId.
- `ctr.Variation`: CauseCode.
- Ràng buộc `core.AppUser.UserType` thêm `CLIENT`.

## 5. Gap API (theo quy ước hiện có: tài nguyên số nhiều, `ApiResponse<T>`, quyền kiểm tra trong service)

| Nhóm | Endpoint mới chính |
|---|---|
| Cost | `GET /api/projects/{id}/cost-intelligence` (lợi nhuận, EV khi đủ dữ liệu), `GET …/cost-anomalies`, `POST …/cost-anomalies/{aid}/resolve`, `GET …/profit-snapshots` |
| Field | `GET/POST /api/projects/{id}/field-issues`, `POST /api/field-issues/{iid}/photos`, `POST …/assign`, `POST …/resolve`, `POST …/verify`; `POST /api/projects/{id}/site-photos` |
| Contract | `POST /api/contracts/{id}/analyze` (tạo job), `GET …/clauses`, `POST …/clauses/{cid}/confirm`, `GET/POST …/obligations`, `GET …/milestones`, `GET/POST …/claims` |
| Cashflow | `GET /api/cashflow?companyId&from&to&grain`, `GET /api/projects/{id}/cashflow`, `POST /api/cashflow/scenarios`, `GET /api/cashflow/working-capital` |
| Tender | `POST /api/tenders/{id}/documents/analyze`, `GET …/requirements`, `POST …/bid-evaluation`, `GET/POST …/pricing-scenarios` |
| BIM | `GET/POST /api/projects/{id}/bim/models`, `POST /api/bim/models/{mid}/versions`, `GET /api/bim/versions/{vid}/elements`, `POST /api/bim/element-links`, `GET /api/bim/versions/{vid}/status?date=` (4D), `GET …/cost` (5D) |
| Benchmark | `GET /api/benchmark/definitions`, `POST /api/benchmark/compare`, `GET/PUT /api/benchmark/consent` |
| Carbon | `GET/POST /api/esg/emission-factors`, `GET/POST /api/projects/{id}/carbon-activities`, `GET /api/projects/{id}/emissions` |
| Client Portal | `/api/client-portal/projects`, `…/{id}/overview`, `…/documents`, `…/approvals`, `…/comments`, `…/assistant`; nội bộ: `/api/projects/{id}/client-access`, `/publications` |

---

## 6. Rủi ro

### 6.1 Kỹ thuật

| Rủi ro | Mức | Biện pháp |
|---|---|---|
| IFC hàng triệu phần tử làm treo trình duyệt / máy chủ | Cao | Xử lý nền, fragments theo tầng, chỉ lưu thuộc tính chính vào CSDL (bulk insert `SqlBulkCopy`), giới hạn kích thước theo gói |
| Thêm runtime Node để xử lý IFC trái nguyên tắc “không đổi stack” | TB | Bắt đầu chuyển đổi phía trình duyệt; tiến trình Node chỉ khi được duyệt |
| Giấy phép (AGPL xeokit, CDDL xBIM, MPL web-ifc) | Cao | Chọn MIT/MPL, không sửa mã MPL, pháp chế xác nhận; ghi `THIRD-PARTY-NOTICES` |
| Lưu trữ tệp cục bộ không đủ cho BIM/ảnh/video | TB | Trừu tượng `IFileStorage` đã có → thêm adapter S3/Blob/MinIO (On-Prem); tải lên theo khối |
| SQL Server 2019 không có kiểu vector | TB | Lưu embedding `varbinary` + tính cosine trong ứng dụng cho tập nhỏ theo tenant/dự án; SQL Server 2025 `VECTOR` là lựa chọn nâng cấp |
| OCR/trích xuất sai điều khoản | Cao | Kiểm tra trích dẫn nguyên văn, trạng thái chờ xác nhận, eval suite cho trích xuất |
| Tải AI tăng chi phí | TB | Ngân sách AI OS sẵn có, cache, tier SMALL cho phân loại |
| Đồng bộ offline gây trùng bản ghi | TB | Khóa idempotency phía client, xung đột → giữ cả hai và hỏi người dùng |

### 6.2 Dữ liệu

| Rủi ro | Biện pháp |
|---|---|
| Ngân sách không gắn WBS → EV sai | Không tính EV/CPI/SPI; hiển thị “thiếu dữ liệu” kèm danh sách thiếu |
| Dự án thiếu diện tích/loại → benchmark so sánh sai | Bắt buộc thuộc tính khi đưa vào benchmark; loại khỏi mẫu nếu thiếu |
| Dự báo bị hiểu là thực tế | Mọi số liệu mang `DataKind`; giao diện tách màu/nhãn “Dự báo”, “AI suy luận” |
| Lộ dữ liệu nội bộ qua Client Portal / AI | Lớp công bố + controller riêng + test truy cập chéo + danh sách công cụ riêng cho trợ lý CĐT |
| Rò rỉ giữa tenant trong benchmark ngành / tri thức | Mọi truy vấn lọc `TenantId`; dữ liệu ngành chỉ từ tập ẩn danh đã đồng ý; test tenant chéo |
| Hệ số phát thải không có nguồn | Bắt buộc nguồn + năm; không có hệ số mặc định; bản ghi thiếu hệ số không được tính |
| Mapping BIM mất khi đổi phiên bản | Chuyển theo GlobalId, đánh dấu `ORPHANED`, báo cáo mapping bị mất |

---

## 7. Thứ tự triển khai (đã điều chỉnh sau audit)

Thứ tự trong prompt được giữ, chỉ điều chỉnh nội dung từng bước theo những gì đã có:

| Giai đoạn | Nội dung | Vì sao ở vị trí này | Độ phức tạp |
|---|---|---|---|
| **S0** ✅ | Audit (tài liệu này) | – | – |
| **S1** ✅ | **Field + Cost Intelligence**: Field Issue hợp nhất + ảnh (`ops.SitePhoto`), báo cáo ngày theo khu vực/thiết bị, nháp offline; Cost: lợi nhuận dự án (HĐ + phát sinh − EAC), EAC có phương pháp, EV/CPI/SPI có điều kiện, ảnh chụp lợi nhuận theo kỳ, bộ phát hiện bất thường theo quy tắc + Profit Protection Agent (OBSERVE/RECOMMEND); sự kiện có version/correlation/dead-letter | Dữ liệu nền đã có; nâng cấp mang lại giá trị ngay | Cao |
| **S2** ✅ | Contract & Claim: đọc hợp đồng có trích dẫn, nghĩa vụ, mốc (`prj.Milestone`), sự kiện, claim nháp | Cần cho Cashflow (mốc thanh toán) | Cao |
| **S3** ✅ | Cashflow: dự báo, kịch bản, vốn lưu động, CEO/CFO dashboard, Financing Agent | Dựa trên S1 + S2 | Cao |
| **S4** ✅ | Tender: đọc HSMT, yêu cầu, Bid/No-Bid, kịch bản giá (dùng lại bộ đọc tài liệu S2 + lịch sử chi phí S1) | Dựa trên S1 + S2 | Cao |
| **S5** ✅ | Digital Twin: BIM upload/xử lý nền/viewer/mapping/4D/5D, agent BIM | Phụ thuộc WBS, tiến độ, chi phí đã chuẩn | Rất cao |
| **S6** ✅ | Benchmark nội bộ (+ thuộc tính dự án); ngành chỉ khi có đồng ý và đủ mẫu | Cần dữ liệu S1–S3 | TB / Cao |
| **S7** ✅ | Carbon | Dữ liệu hoạt động từ kho, thiết bị, hiện trường | TB |
| **S8** ✅ | Client Portal | Cần lớp công bố cho tiến độ, tài liệu, BIM | Cao |
| **S9** ✅ | Unified Intelligence: orchestrator tổng hợp, CEO 360, rủi ro dự án, App Launcher, Global AI Command, dashboard vai trò | Cần các agent chuyên trách S1–S8 | Cao |

**Trạng thái S1 (đã xong):** V010 (`ops.FieldIssue`, `fin.CostAnomaly`, `fin.ProfitSnapshot`, mở rộng `ops.SitePhoto` và `ai.BusinessEvent`), vấn đề hiện trường + ảnh + hàng chờ offline không trùng + bốn mắt, lợi nhuận/EAC/EV có điều kiện, 7 quy tắc bất thường có bằng chứng, quét định kỳ dưới danh tính hệ thống, sự kiện có version/correlation/dead-letter, 2 agent chỉ đọc (DRAFT). Chưa làm trong S1, chuyển sang bước sau: báo cáo ngày theo khu vực/thiết bị (vẫn dùng nhật ký công trường hiện có), ngưỡng quy tắc cấu hình theo tenant. Chi tiết: tài liệu 02 (luồng), 05 (quy tắc), 06 (API), 08 mục 1f (giới hạn).

**Trạng thái S2 (đã xong):** V011 (`ctr.ContractAnalysis`, `ctr.ContractPage`, `ctr.Clause`, `ctr.Obligation`, `ctr.ContractEvent`, `ctr.Claim`, `ctr.ClaimEvidence`; mở rộng `prj.Milestone` với hợp đồng/điều khoản), bộ đọc PDF/Word/TXT theo trang, điều khoản có trích dẫn nguyên văn + trang + độ tin cậy, máy loại trích dẫn không khớp, trạng thái `AI_EXTRACTED → USER_CONFIRMED / REJECTED`, mâu thuẫn, nghĩa vụ/mốc/sự kiện với hạn thông báo và nhắc việc hệ thống, khiếu nại nháp → quy trình `CONTRACT_CLAIM` → người ghi nhận đã gửi, agent hợp đồng (DRAFT, OBSERVE). Ca kiểm thử bắt buộc “hợp đồng có điều khoản mâu thuẫn, AI đọc sai điều khoản” có trong `ContractIntelligenceTests` và E2E. Chưa làm: OCR cho bản scan, tính hạn theo ngày làm việc. Chi tiết: tài liệu 02, 05, 06, 07, 08 mục 1g.

**Trạng thái S3 (đã xong):** V012 (`fin.CashflowItem`, `fin.CashflowScenario`, `fin.CashflowScenarioAdjustment`), bộ máy dự báo thuần (`CashflowEngine`) gom ngân hàng, công nợ (tách theo lệnh chi/kế hoạch chi đã duyệt), hợp đồng (tạm ứng, mốc S2, khối lượng theo tiến độ, giữ lại) không đếm trùng, PO, ngân sách còn lại, khoản dự kiến; mỗi dòng có loại dữ liệu + nguồn; funding gap và ngày thiếu tiền; 5 loại kịch bản + so sánh; vốn lưu động với DSO/DPO có điều kiện; màn CEO/CFO; gợi ý thứ tự thanh toán; job cảnh báo chống trùng; FINANCING_AGENT (DRAFT, OBSERVE, 3 công cụ đọc). Ca kiểm thử bắt buộc “dự báo dòng tiền thiếu dữ liệu” có trong `CashflowTests`, Vitest và E2E. Chưa làm: đa tiền tệ, lịch thuế/lương tự động, tích hợp ngân hàng. Chi tiết: tài liệu 02, 05, 06, 07, 08 mục 1h.

**Trạng thái S4 (đã xong):** V013 (`tnd.DocumentAnalysis`, `tnd.DocumentPage`, `tnd.Requirement` (CHECK: yêu cầu AI phải có nguồn), `tnd.BidCriterion`, `tnd.BidEvaluation`, `tnd.BidEvaluationScore`, `tnd.PricingScenario`, `tnd.PricingScenarioLine`; thêm miền `TENDER` cho agent), bộ đọc tài liệu dùng chung với S2 (`DocumentAiReader`) + đọc Excel/CSV, yêu cầu có tệp/trang/trích dẫn/độ tin cậy và máy loại trích dẫn không khớp, checklist + đáp ứng, Bid/No-Bid có trọng số cấu hình theo công ty với lý do và quyết định của người có thẩm quyền, nhập/kiểm tra BOQ (đơn vị, thiếu dữ liệu, giá lịch sử – không tự áp giá), 4 kịch bản giá + hòa vốn + độ nhạy → trình giá qua `TENDER_PRICE`, nhắc hạn nộp chống trùng, TENDER_AGENT (DRAFT, OBSERVE, 3 công cụ đọc). Ca kiểm thử bắt buộc “BOQ thiếu đơn vị” có trong `TenderIntelligenceTests` (tệp .xlsx thật), Vitest và E2E (CSV). Chưa làm: OCR, gắn mã chi phí tự động khi nhập BOQ, giá thị trường bên ngoài. Chi tiết: tài liệu 02, 05, 06, 07, 08 mục 1i.

**Trạng thái S5 (đã xong):** V014 (schema `bim`: `bim.Model`, `bim.ModelVersion`, `bim.ProcessingJob`, `bim.Storey`, `bim.Element`, `bim.ElementProperty`, `bim.ElementMapping` (khóa ERP riêng; GlobalId chỉ để so khớp), `bim.MappingChange`, `bim.Viewpoint`; `prj.WbsDependency`; miền agent `BIM`), bộ đọc STEP theo luồng tự viết (`IfcStepReader`, không thêm runtime – chọn thay cho phương án (a)/(b) ở mục 3.1 vì không đổi stack và không phụ thuộc RAM máy người dùng cho dữ liệu), job nền có khóa hàng/thử lại/dọn dữ liệu dở, ghi hàng loạt `SqlBulkCopy`, chuyển liên kết theo GlobalId (ORPHANED/RESTORED + lịch sử), 4D (`FourDEngine`: trạng thái, CPM, vòng lặp), 5D (`FiveDEngine`: một khoản – một lần), đối chiếu khối lượng, 4 công cụ đọc + DIGITAL_TWIN_AGENT (OBSERVE). Viewer: **web-ifc 0.0.81 (MPL-2.0, không sửa) + three 0.187 (MIT)** – không dùng That Open Components để giảm phụ thuộc; xeokit (AGPL), APS (đám mây) và xBIM (CDDL) bị loại. Test: `IfcReaderTests` (13), `BimEngineTests` (7), `BimTests` (5, SQL Server thật: tải/xử lý nền/liên kết qua 4 phiên bản, tệp lỗi, 30 000 cấu kiện, 4D/5D, quyền + tenant chéo, cài pilot), Vitest `bim.test.tsx` (12), E2E `bim.e2e.cjs`. Bốn ca bắt buộc của Phần XIX: IFC lỗi ✔, IFC lớn ✔ (30 000 cấu kiện trong test tích hợp; mô hình sinh theo luồng ở test đơn vị), đổi phiên bản ✔, mất mapping sau cập nhật ✔.

**Trạng thái S6 (đã xong):** V015 (cột mới của `prj.Project`: `GrossFloorArea`, `FloorsAbove/Below`, `Region`, `Province`, `DeliveryMethod`, `BenchmarkExcluded` + lý do; schema `bmk`: `bmk.Definition` (31 chỉ số, seed bằng MERGE – idempotent), `bmk.DataSet`, `bmk.Observation`, `bmk.Comparison`, `bmk.SharingConsent` (chỉ thêm), `bmk.IndustryObservation` (không có khóa doanh nghiệp/dự án, chỉ mã HMAC)); `BenchmarkEngine` thuần (cổng loại trừ có lý do, phân vị kiểu PERCENTILE_CONT, vị trí theo hướng đánh giá); `BenchmarkService` (quyền theo nhóm chỉ số, phạm vi dự án, so sánh chỉ khi tương đồng, số mẫu và “Không đủ mẫu”, xếp hạng, rủi ro chi phí, NCC, báo cáo đã lưu tính lại theo người đọc, đồng ý chia sẻ theo loại dữ liệu); `BenchmarkScheduler` 6 giờ/lần; quyền `bmk.benchmark.view/manage`, `bmk.consent.manage`; agent BENCHMARK_AGENT (OBSERVE, vai trò `AI_AGENT_BENCHMARK`, 4 công cụ đọc, nghe `Benchmark.DataSetComputed`). Kiểm thử: xUnit `BenchmarkTests` (4, SQL Server thật: không đủ mẫu, không tương đồng, phạm vi + quyền nhóm, đồng ý/ngưỡng ẩn danh/thu hồi, cách ly giữa 2 công ty, rủi ro chi phí từ PO thật, lịch, template agent) + `BenchmarkEngineTests` (5); Vitest `benchmark.test.tsx`; E2E `e2e/benchmark.e2e.cjs`. Giới hạn: tài liệu 08 §1k.

**Trạng thái S7 (đã xong):** V016 (cột `eqp.Equipment.FuelType`; schema `esg`: `esg.EmissionFactor`, `esg.ActivityRecord`, `esg.EmissionRecord`, `esg.Target`, `esg.Report`; miền agent SUSTAINABILITY). Đúng thiết kế §3.8: không cài sẵn hệ số; thiếu hệ số → `MISSING_FACTOR` với giá trị NULL (test bắt buộc “Carbon emission thiếu hệ số”), tính lại khi có hệ số; tự động từ phiếu xuất/trả kho và nhật ký thiết bị (máy thuê → Scope 3), nhập tay điện/nước/vận chuyển/chất thải/thầu phụ có chứng từ; `UNVERIFIED` mặc định, xác minh cần quyền + tài liệu, không tự xác minh. Dashboard đủ các chiều yêu cầu + mức đầy đủ dữ liệu + giả định; bất thường theo quy tắc, so sánh phương án vật liệu, mục tiêu, báo cáo ESG nháp; agent Bền vững chỉ đọc (DRAFT/OBSERVE). Chi tiết: tài liệu 02, 05, 06, 07, 08 mục 1l.

**Trạng thái S8 (đã xong):** V017 (loại người dùng `CLIENT` + CHECK không là quản trị tenant; schema `cpt`: `cpt.ProjectSetting`, `cpt.ProjectAccess`, `cpt.Publication`, `cpt.PublicationVersion`, `cpt.Report`, `cpt.Thread`, `cpt.Message`, `cpt.Approval`, `cpt.ApprovalItem`, `cpt.ApprovalHistory` (CHECK: quyết định phải phía CLIENT và đã xác thực lại), `cpt.ActivityLog`). Đúng thiết kế §3.9: API riêng `/api/client-portal` + middleware cách ly (API nội bộ → 403), lớp công bố (tài liệu ghim phiên bản, ảnh, vấn đề, BIM, báo cáo chốt số liệu), mục trực tiếp do nhà thầu bật; ca bắt buộc “CĐT đổi projectId trên URL / truy cập URL dự án khác → 404” có trong `ClientPortalTests` và E2E. Phê duyệt có xác thực lại (khóa sau 5 lần), lịch sử vòng, audit, sự kiện `ClientPortal.ApprovalDecided` / `ClientPortal.FeedbackReceived`, thông báo hai phía; trợ lý CĐT tất định chạy bằng quyền của người hỏi. Kiểm thử: xUnit `ClientPortalTests` (7, SQL Server thật) + `ClientPortalEngineTests` (18), Vitest `clientportal.test.tsx` (12), E2E `e2e/client-portal.e2e.cjs`. Giới hạn: tài liệu 08 §1m.

**Trạng thái S9 (đã xong):** V018 (schema `intel`: `intel.ProjectRiskSnapshot`, `intel.RiskRefresh`, `intel.ConsumerCheckpoint`, `intel.Recommendation`, `intel.CommandLog`; `ai.AutonomyPolicy`; quyền `intel.insight.view`, `intel.recommendation.manage`; vai trò `AI_AGENT_INTEL`); `SignalCollector` đọc trực tiếp dịch vụ/repository của các phân hệ theo quyền người xem, `RiskEngine` thuần (15 yếu tố, 8 quy tắc khuyến nghị), `CommandParser` theo quy tắc, `IntelligenceWorker` + `IntelligenceScheduler` (sự kiện → hàng đợi → đánh giá, dead-letter), `AutonomyMatrix` trong ToolEngine; API `/api/intelligence`, `/api/ai/autonomy-policies`; UI `/intelligence`, `/apps`, tab Tổng hợp 360, Hỏi Conbase (Ctrl+J), tab Mức tự chủ. Kiểm thử: `UnifiedIntelligenceUnitTests` (20 ca), `UnifiedIntelligenceTests` (4, SQL Server thật), Vitest `unified.test.tsx` (8), E2E `unified.e2e.cjs`.

## 8. Tiêu chí nghiệm thu chung cho mỗi giai đoạn S1–S9

Một chức năng chỉ “xong” khi đủ:
1. Migration viết tay chạy sạch và idempotent.
2. API qua service có kiểm tra quyền và phạm vi.
3. UI kết nối API, có bản di động khi là nghiệp vụ hiện trường.
4. Validation.
5. Workflow nếu có phê duyệt.
6. Audit.
7. Báo cáo/view `rpt.vw_*` khi cần.
8. Agent AI có công cụ, quyền, đầu ra, eval suite và mức mặc định OBSERVE.
9. Test: xUnit trên SQL Server thật (gồm quyền, tenant chéo, chống trùng), Vitest, E2E Playwright.
10. Tài liệu.
11. **Không có dữ liệu mẫu giả.**

Tiêu chí riêng cho từng năng lực lấy nguyên văn từ Phần XXI của yêu cầu. Bổ sung các ca kiểm thử đặc biệt của Phần XIX vào đúng giai đoạn:

| Giai đoạn | Ca kiểm thử bắt buộc |
|---|---|
| S1 | Chi phí ghi trùng, báo cáo hiện trường không có ảnh |
| S2 | Hợp đồng có điều khoản mâu thuẫn, AI đọc sai điều khoản |
| S3 | Dự báo dòng tiền thiếu dữ liệu |
| S4 | BOQ thiếu đơn vị |
| S5 | IFC lỗi, IFC lớn, mất mapping sau khi đổi phiên bản |
| S6 | Dữ liệu benchmark không đủ mẫu |
| S7 | Thiếu hệ số phát thải |
| S8 | CĐT truy cập URL dự án khác |
| S9 | Người dùng không có quyền một mảng (không lộ qua điểm rủi ro, lệnh hay khuyến nghị); sự kiện chưa ổn định không bị bỏ qua |
| Mọi giai đoạn | Agent truy cập tenant khác |
