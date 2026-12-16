# 18. Quản lý chi phí dự án (WBS – CBS – Cost Control) và tách cấu trúc thương mại / thi công

Trạng thái: **Giai đoạn 1 (audit) và Giai đoạn 2 (thiết kế) – chưa triển khai.** Tài liệu này là cơ sở để duyệt trước khi thay đổi cơ sở dữ liệu và nghiệp vụ. Mã nguồn đối chiếu: commit `ef7b5ed` (V001–V059).

---

## 1. Kết quả audit – những gì CONBASE đã có

### 1.1. Bảng dữ liệu hiện có liên quan

| Nhu cầu | Bảng / thành phần hiện có | Ghi chú |
|---|---|---|
| WBS từng dự án | `prj.WbsItem` (ParentId, Level ≤ 10, WbsCode duy nhất trong dự án, SortOrder, Weight, ProgressPercent, kế hoạch / thực tế, PhaseId) | Đã là cây riêng của từng dự án, không có bộ giai đoạn cứng. API `/api/projects/{id}/wbs` thêm / sửa / xóa, chống vòng lặp, tiến độ tính từ lá. |
| Giai đoạn | `prj.Phase` (PhaseCode, PhaseName, ngày) + `prj.WbsItem.PhaseId` | Song song với cây WBS – nguồn trùng lặp tiềm ẩn (xem 1.3). |
| CBS | `est.CostCode` (ParentId – phân cấp, CostElement: MATERIAL / LABOR / EQUIPMENT / SUBCONTRACT / OVERHEAD / OTHER, IsActive) | Dùng chung toàn tenant; API `/api/boqs/cost-codes`. Thiếu: mô tả, trực tiếp / gián tiếp, cố định / biến đổi, đơn vị tính, quy tắc phân bổ. |
| BOQ | `est.Boq` (BoqType TENDER / CONTRACT / BASELINE / VARIATION, VersionNo, SourceBoqId, IsLocked), `est.BoqItem` (cây, WbsItemId, CostCodeId, SourceItemId) | Một loại cấu trúc dùng cho cả thương mại và thi công. |
| Dự toán thi công | `est.Estimate` (TENDER / BUDGET / REVISED, version, quy trình duyệt), `est.EstimateLine` (BoqItemId, CostElement, NormQuantity – định mức, UnitCost, CostCodeId) | Định mức vật tư / nhân công / máy đã có, nhưng dòng dự toán **bám vào dòng BOQ** chứ không vào WBS. |
| Ngân sách | `fin.Budget` (ORIGINAL / REVISED, VersionNo, IsCurrent, EstimateId, quy trình duyệt), `fin.BudgetLine` (CostCodeId × WbsItemId) | Đã có ma trận WBS × CBS và phiên bản không ghi đè (bản mới chép bản hiện hành, duyệt xong mới thành hiện hành). Thiếu: phân kỳ thời gian, nhập Excel, lập từ dự toán theo WBS. |
| Sổ chi phí dự án | `fin.ProjectLedger` (Category COST / REVENUE, Stage COMMITTED / INCURRED / SETTLED, CostCodeId, **WbsItemId**, SourceType / SourceId / SourceLineId, ReversalOfId, FiscalPeriodId, V059: FxAmount / FxRate) | Chỉ ghi thêm, điều chỉnh bằng bút toán đảo. Đây là **bảng sự kiện chi phí duy nhất** – nền tảng tốt cho Cost Control. |
| Dự báo | `fin.CostForecast` (theo CostCodeId, mỗi ngày một số) | Chưa theo WBS, chỉ nhập tay. |
| EAC / lợi nhuận | `CostReport` (Budget, Committed, Incurred, ETC, EAC, Variance theo mã chi phí), `fin.ProfitSnapshot` (EAC, lợi nhuận, CPI, SPI), Cost Intelligence | Có EAC nhưng chỉ theo CBS, không theo WBS. |
| Phát sinh / thay đổi | `ctr.Variation` + `ctr.VariationLine` (theo BoqItemId), `ctr.Appendix`, ngân sách REVISED, dự toán REVISED | Đủ chứng từ, chưa có màn hình tổng hợp “Change Order”. |
| Phân bổ | `pay.CashVoucherAllocation` (nhiều dự án × mã chi phí, theo số tiền hoặc tỷ lệ), `eqp.DepreciationAllocation` (khấu hao theo ngày sử dụng ở dự án) | Phân bổ giữa các dự án; chưa phân bổ xuống WBS. |
| Quyết toán | `acp.FinalSettlement` (theo hợp đồng), `pur` quyết toán NCC | Chưa có quyết toán theo WBS / giai đoạn / dự án. |
| Nhân công | `fin.LaborCostImport` (lô HrOnline × kỳ, chống nhập trùng) | Theo dự án, chưa xuống WBS. |
| Báo cáo | Report Studio: `rpt.vw_ProjectLedger`, `rpt.vw_ProjectBudget`, `rpt.vw_WbsItem` | Chưa có view WBS × CBS × Budget / Committed / Actual / EAC. |
| AI | Công cụ `fin.project_cost_summary`, `fin.cost_intelligence`, `fin.list_cost_anomalies`, `intel.project_overview` (chỉ đọc) | Chưa trả lời theo WBS / CBS, chưa có kịch bản trễ tiến độ. |
| Excel | ClosedXML (xuất), ExcelDataReader (đọc) | Dùng được cho nhập / xuất WBS, ngân sách. |
| Nhật ký | `core.AuditLog` (mọi thay đổi WBS / ngân sách đã ghi) | Dùng làm lịch sử thay đổi cấu trúc. |

### 1.2. Nguồn ghi sổ chi phí dự án hiện nay (`LedgerPosting`)

| Chứng từ | Giai đoạn sổ | Mã chi phí (CBS) | WBS |
|---|---|---|---|
| Đơn mua hàng duyệt | COMMITTED | theo dòng | — |
| Hợp đồng (chi phí / doanh thu), phát sinh, điều chỉnh quyết toán | COMMITTED | — | — |
| Xuất kho cho dự án (trừ hoàn trả) | INCURRED | theo dòng | — |
| Nghiệm thu thầu phụ / chủ đầu tư | INCURRED | — | — |
| Hóa đơn mua vào **không** theo đơn hàng | INCURRED | — | — |
| Phiếu yêu cầu thanh toán chi phí | INCURRED | theo phiếu | — |
| Chi phí vận hành thiết bị, khấu hao phân bổ | INCURRED | — | — |
| Nhân công HrOnline | INCURRED | — | — |
| Phiếu chi khác phân bổ dự án | INCURRED / SETTLED | theo dòng | — |
| Lệnh chi trả công nợ, phiếu thu | SETTLED | — | — |

Quy tắc chống trùng đã có: hóa đơn theo đơn hàng **không** ghi INCURRED (chi phí vật tư ghi khi xuất kho); thanh toán chỉ ghi SETTLED (không cộng vào chi phí thực tế); hóa đơn không vượt giá trị đơn hàng; mỗi lô HrOnline chỉ nhập một lần; hủy chứng từ = bút toán đảo.

### 1.3. Lỗ hổng và rủi ro phát hiện

| # | Mức | Phát hiện | Hậu quả |
|---|---|---|---|
| A1 (đã sửa ở V060) | **Cao – dữ liệu tài chính** | Hóa đơn mua vào của **thầu phụ** nhập như “hóa đơn không theo đơn hàng” (`ApInvoiceInput` không có ContractId) ghi INCURRED, trong khi nghiệm thu thầu phụ của cùng hợp đồng cũng ghi INCURRED. Không có quy tắc chặn. | Chi phí thực tế thầu phụ có thể bị **tính hai lần** (nghiệm thu + hóa đơn). |
| A2 | Cao | Cột `fin.ProjectLedger.WbsItemId` có nhưng **không chứng từ nào ghi**; hợp đồng, nghiệm thu, hóa đơn, nhân công, thiết bị không ghi mã chi phí. | Không tổng hợp được chi phí theo WBS; theo CBS chỉ đúng một phần. |
| A3 | Trung bình | Đơn hàng / hợp đồng không phân bổ được cho nhiều WBS / CBS (một hợp đồng = một dòng sổ). | Không đáp ứng “một hợp đồng cho nhiều công việc”. |
| A4 | Trung bình | Dự toán thi công bám dòng BOQ (cấu trúc thương mại); không có BOQ thi công độc lập và không có bảng liên kết thương mại ↔ thi công. | Không tính được lợi nhuận theo hạng mục thương mại / công việc thi công. |
| A5 | Trung bình | `prj.Phase` song song cây WBS. | Hai nơi khai báo giai đoạn. |
| A6 | Thấp | Xóa WBS chỉ kiểm tra báo cáo tiến độ; chứng từ khác bị chặn bởi khóa ngoại (lỗi chung 409) thay vì thông báo rõ. Không có trạng thái “ngừng sử dụng”. | Trải nghiệm kém, không ẩn được hạng mục cũ. |
| A7 | Thấp | Dự báo (ETC) chỉ nhập tay theo mã chi phí; ngân sách không phân kỳ. | EAC thô, không có xu hướng theo tháng. |
| A8 | Thấp | Chưa có kiểm soát vượt ngân sách khi duyệt chứng từ (chỉ cảnh báo trên báo cáo). | Chưa đạt quy tắc 8.1. |

---

## 2. Nguyên tắc thiết kế

1. **Không tạo module song song.** WBS thi công = `prj.WbsItem`; CBS = `est.CostCode`; ngân sách = `fin.Budget`; sổ sự kiện chi phí = `fin.ProjectLedger`; thương mại = BOQ loại CONTRACT + hợp đồng doanh thu + `ctr.Variation`. Tên bảng mới theo quy ước `schema.PascalCase` hiện có (không dùng `Project_WBS…`).
2. **Một chứng từ gốc – một lần ghi chi phí thực tế.** Bảng “nguồn ghi nhận” (mục 4.3) quyết định chứng từ nào ghi INCURRED; các chứng từ còn lại chỉ đối chiếu.
3. **Sổ chỉ ghi thêm.** Phân bổ lại = đảo + ghi mới; không sửa số đã ghi; ngân sách duyệt rồi chỉ thay bằng phiên bản mới.
4. **Dữ liệu cũ giữ nguyên.** Bút toán trước nâng cấp không có WBS → nhóm “Chưa phân bổ WBS”; kế toán phân bổ lại bằng chức năng có kiểm soát, không chạy script sửa dữ liệu production.
5. **Quyền ở server, phạm vi dự án** như hiện tại (`ProjectAccessAsync` + quyền chức năng); AI chỉ đọc / đề xuất.

---

## 3. Thiết kế dữ liệu (migration dự kiến)

### V062 – WBS nâng cao (đã làm)
- **Đã làm**: `NodeType`, `Status`, `Description`; mẫu (`prj.WbsTemplate` / `Item`); phiên bản (`prj.WbsBaseline` / `Item`) + so sánh; chuyển nhánh theo lô (thay kéo thả bằng nút lên / xuống / chuyển – dùng được bằng bàn phím); sao chép từ dự án / mẫu; tạo từ BOQ; nhập / xuất Excel; ngừng sử dụng cả nhánh; xóa kiểm tra mọi bảng tham chiếu. Sửa thêm lỗi có sẵn: kiểm tra WBS của sự cố hiện trường dùng cột không tồn tại.
- **Để sau**: `IsCostBearing` (đi cùng V063 – phân bổ chi phí theo WBS), thiết lập `WBS_CODE_PATTERN` (hiện gợi ý *mã cha + .NN*).
- Thiết kế ban đầu:
- `prj.WbsItem` thêm: `NodeType nvarchar(30) NULL` (nhãn tự do theo cấu hình: Giai đoạn / Hạng mục / Công việc…, không cố định), `Status` (ACTIVE / INACTIVE), `Description`, `IsCostBearing bit` (cho phép ghi chi phí – mặc định lá).
- `prj.WbsTemplate`, `prj.WbsTemplateItem` (cây mẫu cấp công ty: mã tương đối, tên, NodeType, thứ tự).
- `prj.WbsBaseline` (+ `WbsBaselineItem`): ảnh chụp cây WBS khi duyệt ngân sách / theo yêu cầu = “phiên bản WBS”; lịch sử từng thao tác vẫn ở `core.AuditLog`.
- Quy tắc sinh mã: thiết lập công ty `WBS_CODE_PATTERN` (ví dụ `{PROJECT}-GD{L1:00}-{L2:00}-{L3:000}`), người dùng vẫn sửa được; mã duy nhất trong dự án (đã có).
- `prj.Phase`: giữ nguyên cho dữ liệu cũ; giai đoạn mới khai báo là nút cấp 1 của cây WBS (không bắt buộc dùng `prj.Phase`).
- Chức năng: kéo thả (đổi ParentId / SortOrder theo lô, trong một giao dịch), sao chép từ dự án khác / từ mẫu, khởi tạo từ BOQ, nhập / xuất Excel, ngừng sử dụng; xóa chỉ khi chưa có chứng từ (kiểm tra rõ ràng mọi bảng tham chiếu).

### V060 – Sửa A1 (đã làm)
- `fin.ApInvoice.OutsideContract` + CHECK không cùng đơn hàng và hồ sơ. Hóa đơn thầu phụ gắn hồ sơ thanh toán đã xác nhận: không công nợ / chi phí / bút toán thứ hai, tổng hóa đơn ≤ hồ sơ. Không đơn hàng / hồ sơ mà đối tác có hợp đồng chi phí đã ký trên dự án → phải đánh dấu *ngoài hợp đồng*. Dữ liệu cũ không sửa; rà soát chỉ đọc bằng `database/checks/V060_a1_subcontract_invoice_review.sql`.

### V061 – CBS (đã làm)
- `est.CostCode` thêm: `Description`, `CostBehavior` (DIRECT / INDIRECT), `Variability` (FIXED / VARIABLE), `DefaultUomId`, `AllocationRule` (NONE / VALUE / RATIO / QUANTITY / TIME / FACTOR), `IsTimeRelated bit` (dùng cho kịch bản trễ tiến độ), `SortOrder`.
- Nút **Nạp CBS mặc định** (11 nhóm trong yêu cầu) – chỉ thêm khi doanh nghiệp bấm, không ghi đè mã đã có (giống *Nạp hệ thống tài khoản* của sổ cái).

### V063 – Phân bổ đa chiều và WBS trên sổ chi phí
- `fin.CostAllocation`: `SourceType`, `SourceId`, `SourceLineId`, `ProjectId`, `WbsItemId NULL`, `CostCodeId NULL`, `Method` (VALUE / RATIO / QUANTITY / TIME / FACTOR / MANUAL), `Ratio`, `Quantity`, `Factor`, `Amount`, `VersionNo`, `Status` (DRAFT / ACTIVE / SUPERSEDED), người / giờ. UNIQUE (nguồn, dòng, WBS, CBS, phiên bản). Kiểm tra: tổng = giá trị nguồn (dư đồng cuối dồn dòng cuối), không âm, không vượt nguồn.
- `LedgerPosting` thêm `WbsItemId`; bộ ghi sổ tách một dòng nguồn thành nhiều dòng sổ theo phân bổ ACTIVE. Đổi phân bổ = phiên bản mới → đảo dòng cũ + ghi dòng mới (cùng ngày ghi sổ, kiểm tra kỳ khóa).
- Chính sách dự án `fin.ProjectCostPolicy`: thiếu WBS / CBS khi ghi chính thức (ALLOW / WARN / BLOCK), vượt ngân sách (NONE / WARN / REQUIRE_APPROVAL – đưa vào điều kiện quy trình duyệt hiện có), phương pháp EAC mặc định.
- Bổ sung WBS / CBS vào: dòng đơn hàng (đã có CostCodeId), dòng hợp đồng chi phí, nghiệm thu (đã có WbsItemId cấp phiếu), hóa đơn mua không theo đơn, phiếu chi phí, chi phí thiết bị, nhân công (phân bổ theo WBS), xuất kho (đã có CostCodeId).

### V064 – Ngân sách
- `fin.BudgetLinePeriod` (BudgetLineId, PeriodStart tháng, Amount) – phân kỳ tùy chọn, tổng ≤ dòng.
- Lập ngân sách từ dự toán thi công, từ BOQ thi công, nhập Excel, phân bổ thủ công – đều tạo **bản nháp mới**, bản đã duyệt không sửa.
- Bốn trạng thái yêu cầu ánh xạ vào mô hình sẵn có: ban đầu = ORIGINAL; điều chỉnh = REVISED; được duyệt = Status APPROVED; hiện hành = IsCurrent.

### V065 – Dự báo và EAC
- `fin.CostForecast` thêm `WbsItemId`, `Method` (MANUAL / REMAINING_QTY / BUDGET_REMAINING / CPI), `RemainingQuantity`, `UnitCost`; khóa (dự án, WBS, CBS, ngày).
- EAC = Actual (INCURRED) + ETC; ETC mặc định theo phương pháp dự án: BUDGET_REMAINING = max(Budget − Actual, Committed − Actual, 0); CPI = (Budget − EV) / CPI; REMAINING_QTY = khối lượng còn lại × đơn giá dự kiến; MANUAL = số nhập. Variance = Budget duyệt − EAC.

### V066 – Tách cấu trúc thương mại / thi công + Mapping
- Thương mại: BOQ `CONTRACT` gắn hợp đồng doanh thu (đã có) + `ctr.VariationLine` đã duyệt + nghiệm thu chủ đầu tư + doanh thu.
- Thi công: thêm `BoqType = 'CONSTRUCTION'` (BOQ thi công, dòng gắn `WbsItemId` – cột đã có); dự toán thi công (`est.Estimate` BUDGET / REVISED) lập trên BOQ thi công; hai cấu trúc không cần cùng số cấp hay mã.
- `est.BoqMapping`: `CommercialBoqItemId`, `ConstructionBoqItemId NULL`, `WbsItemId NULL` (một trong hai), `Method` (VALUE / RATIO / QUANTITY / MANUAL), `Rate`, `Value`, `Quantity`, `VersionNo`, `Status` (DRAFT / APPROVED / SUPERSEDED), `EffectiveDate`, `WorkflowInstanceId`. Nhiều – nhiều; tổng tỷ lệ của một dòng thương mại ≤ 100 % (giá trị ≤ giá trị dòng); không ghi đè dữ liệu nguồn.
- Thay đổi: phát sinh / phụ lục hợp đồng chủ đầu tư được duyệt → **không** sửa dự toán; tạo cảnh báo “mapping bị ảnh hưởng” liệt kê WBS liên quan; người có quyền duyệt phiên bản mapping mới. Đổi dự toán thi công → cập nhật ngân sách / EAC / cảnh báo lợi nhuận, **không** đổi giá trị hợp đồng.
- Lợi nhuận: Contract Revenue, Approved Variation, Allocated Revenue, Construction Budget, Committed, Actual, ETC, EAC, Forecast Profit, Margin – theo dự án / hợp đồng / hạng mục thương mại / giai đoạn / công việc. Chi phí chung, gián tiếp, dự phòng chưa phân bổ hiện thành dòng riêng; công việc thi công chưa có doanh thu được cảnh báo.

### V067 – Quyết toán chi phí theo WBS
- `fin.CostSettlement` (+ dòng): quyết toán công việc / hạng mục / giai đoạn / toàn dự án – chốt số Budget / Committed / Actual tại ngày, liên kết nghiệm thu, hợp đồng, hóa đơn, bút toán sổ cái; quy trình duyệt hiện có; sau quyết toán WBS đó không nhận chi phí mới trừ khi mở lại có duyệt.

### Report Studio / AI
- Views mới: `rpt.vw_ProjectCostControl` (dự án × WBS × CBS × Budget / Committed / Actual / ETC / EAC / Variance), `rpt.vw_ProjectCostMonthly`, `rpt.vw_BoqMapping`, `rpt.vw_ProjectProfitability`; đăng ký nguồn dữ liệu, chiều, chỉ số trong lớp ngữ nghĩa, áp phạm vi dự án như các view hiện có.
- Công cụ AI chỉ đọc: `fin.cost_breakdown` (WBS / CBS / tỷ trọng), `fin.cost_overrun_ranking`, `fin.eac_delay_scenario` (trễ N ngày → chi phí các mã CBS `IsTimeRelated` × đơn giá ngày bình quân từ thực tế), `fin.profitability`. Mọi thay đổi ngân sách / hợp đồng / thanh toán vẫn qua quy trình duyệt.

---

## 4. Quy tắc nghiệp vụ

### 4.1. Ma trận nguồn ghi nhận (chống trùng)

| Bản chất chi phí | COMMITTED từ | INCURRED (thực tế) từ | Chỉ đối chiếu, không ghi chi phí |
|---|---|---|---|
| Vật tư qua kho | Đơn hàng | Xuất kho cho dự án (trừ hoàn trả) | Nhập kho (là tồn kho), hóa đơn theo đơn, thanh toán |
| Vật tư / dịch vụ không qua kho, không đơn hàng | — | Hóa đơn mua vào / phiếu chi phí | Thanh toán |
| Thầu phụ | Hợp đồng + phụ lục / phát sinh duyệt | Nghiệm thu thầu phụ | **Hóa đơn của thầu phụ (sửa A1)**, hồ sơ thanh toán, thanh toán |
| Thiết bị | Hợp đồng thuê / mua | Chi phí vận hành, khấu hao phân bổ, nghiệm thu hợp đồng thuê | Thanh toán |
| Nhân công | — | Lô HrOnline (phân bổ WBS) | — |
| Chi phí chung | — | Phiếu chi phí / phiếu chi khác phân bổ | Thanh toán |

Phụ lục / phát sinh chỉ ghi **phần chênh lệch** (đã như vậy); nhiều lần thanh toán chỉ ghi SETTLED.

### 4.2. Kiểm soát
Vượt ngân sách theo chính sách dự án; ngân sách duyệt chỉ sửa bằng phiên bản; không xóa WBS đã có chứng từ (ngừng sử dụng thay thế); mọi dòng sổ giữ SourceType / SourceId / SourceLineId; kỳ khóa chặn ghi / đảo; nhật ký kiểm toán cho mọi thao tác cấu trúc, phân bổ, mapping.

---

## 5. Giao diện (trong trang dự án, nhóm *Tài chính* và *Thi công* hiện có – không thêm nhóm menu mới quá 10 mục)

| Màn hình | Vị trí |
|---|---|
| Project Overview (chi phí) | Thẻ *Chi phí* hiện có, thêm EAC / lợi nhuận dự kiến / cảnh báo |
| WBS Builder | *Thi công → Tiến độ* nâng thành cây kéo thả + cột ngân sách / chi phí / vượt |
| CBS Management | Trang mới *Danh mục → Mã chi phí* dạng cây (hiện chỉ có API `/api/boqs/cost-codes` và ô chọn trong BOQ / phiếu chi phí / đề nghị mua) |
| Ma trận ngân sách | *Tài chính → Ngân sách* (WBS hàng × CBS cột) |
| Cost Control | *Tài chính → Kiểm soát chi phí* (drill-down tới chứng từ) |
| Phân bổ chi phí | Ngay trên chứng từ nguồn + danh sách *Chưa phân bổ* |
| Change Order | *Thương mại → Phát sinh & thay đổi* tổng hợp phát sinh hợp đồng, phiên bản dự toán / ngân sách / mapping |
| Liên kết thương mại ↔ thi công | *Thương mại → BOQ* |
| Dashboard chi phí | Report Studio – mẫu dashboard dựng từ view mới |

---

## 6. Lộ trình triển khai đề xuất (mỗi bước: migration + rollback + kiểm thử + tài liệu + commit riêng)

| Bước | Nội dung | Ảnh hưởng nghiệp vụ hiện tại |
|---|---|---|
| 1 | V060 sửa A1, V061 CBS mở rộng, V062 WBS Builder (trạng thái, chuyển / sắp xếp, mẫu, sao chép, BOQ, Excel, baseline) – **đã làm** | Thấp; A1 thay đổi cách ghi chi phí hóa đơn thầu phụ từ bản này trở đi |
| 2 | V063: phân bổ đa chiều, WBS trên sổ, chính sách dự án | Trung bình – thêm bước chọn WBS / CBS trên chứng từ (mặc định cảnh báo, không chặn) |
| 3 | V064–V065: ngân sách phân kỳ / nhập Excel / từ dự toán, dự báo theo WBS, EAC, màn hình Cost Control | Thấp |
| 4 | V066: BOQ thi công, mapping, lợi nhuận hai cấu trúc, Change Order | Thấp – BOQ / dự toán cũ giữ nguyên |
| 5 | V067 + Report Studio + AI + dashboard + bộ kiểm thử nghiệm thu (mục 11 và mục 6 của yêu cầu) | Thấp |

Kịch bản kiểm thử bắt buộc của yêu cầu (hai dự án hai cây WBS khác nhau; mẫu WBS; ngân sách WBS × CBS; một hợp đồng → nhiều công việc; nhiều hợp đồng → một công việc; nhập / xuất kho đúng thời điểm; nghiệm thu nhiều đợt; nhân công; điều chỉnh ngân sách; EAC; chống trùng; phân quyền / nhật ký; Commercial BOQ 5 dòng ↔ WBS 20 dòng; 1 → 4; 2 → 1; công việc chưa mapping; chi phí chung chưa phân bổ; phụ lục tăng giá trị; đổi dự toán không đổi hợp đồng) được viết thành kiểm thử tích hợp ở bước tương ứng.
