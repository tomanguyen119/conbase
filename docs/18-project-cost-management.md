# 18. Quản lý chi phí dự án (WBS – CBS – Cost Control) và tách cấu trúc thương mại / thi công

Trạng thái: **đã triển khai đủ 6 bước (V060–V068)** trong mã nguồn, có kiểm thử; **chưa triển khai lên production** (chờ duyệt). Phần audit / thiết kế ban đầu (đối chiếu commit `ef7b5ed`, V001–V059) giữ nguyên bên dưới làm cơ sở.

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
- **Đã làm ở V069**: `IsCostBearing`, thiết lập `WBS_CODE_PATTERN`, kéo thả bằng chuột (xem V069).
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

### V063 – Phân bổ chi phí theo WBS / CBS và chính sách dự án (đã làm)
- **Thay đổi so với thiết kế ban đầu (lý do kỹ thuật).** Thiết kế ban đầu là *tách một dòng nguồn thành nhiều dòng sổ; đổi phân bổ = đảo dòng cũ + ghi dòng mới*. Khi rà soát mã nguồn trước khi làm, cách này phá ba nghiệp vụ đang chạy: (1) chỉ mục duy nhất `UX_fin_ProjectLedger_1` cho phép **một** dòng sổ cho mỗi (nguồn, dòng nguồn, giai đoạn); (2) sổ cái TT99 định khoản **mọi** dòng `PROJECT_LEDGER` nghiệm thu / thiết bị / nhân công / phiếu chi khác (kể cả dòng đảo) – đảo + ghi lại sẽ sinh thêm bút toán kế toán chỉ vì đổi cách chia WBS; (3) chi phí thiết bị coi “có dòng đảo” là *đã hủy*. Vì vậy V063 **không ghi lại sổ**: phân bổ là bảng riêng có phiên bản, áp vào dòng sổ khi đọc (hàm `fin.fn_ProjectCostAllocated`). Sổ chi phí, sổ cái, đối chiếu chứng từ và tổng số không đổi.
- **Bảng** `fin.CostAllocation` (một phiên bản phân bổ của một chứng từ: `SourceType`, `SourceId`, `VersionNo`, `Method` VALUE / RATIO / QUANTITY / TIME / FACTOR, `Status` ACTIVE / SUPERSEDED / CANCELLED, `Reason`, người / giờ tạo, đóng; tối đa một ACTIVE cho mỗi chứng từ) + `fin.CostAllocationLine` (`WbsItemId` và / hoặc `CostCodeId`, `BasisValue` > 0, thứ tự, ghi chú). `fin.ProjectCostPolicy` (`MissingWbsRule` ALLOW / WARN / BLOCK, mặc định WARN khi chưa có dòng).
- **Cách chia khi đọc**: dòng sổ dùng (1) phân bổ ACTIVE của chính chứng từ, nếu không thì (2) WBS ghi trên dòng sổ (nghiệm thu, phiếu kho có chọn WBS), nếu không thì (3) phân bổ ACTIVE của **hợp đồng** (cho nghiệm thu, phát sinh, quyết toán của hợp đồng đó), nếu không là *Chưa phân bổ*. Phần chia = số tiền dòng × giá trị dòng phân bổ / tổng, làm tròn theo số lẻ của loại tiền dự án, dòng cuối nhận phần dư → tổng các phần luôn bằng dòng sổ. Mã chi phí trên dòng phân bổ thay mã của dòng sổ; để trống thì giữ mã của dòng sổ.
- **Kiểm tra**: chứng từ phải là chi phí của dự án (đã ghi sổ, hoặc đang chờ duyệt: đơn hàng, hợp đồng chi phí, phát sinh, nghiệm thu thầu phụ, hóa đơn không đơn hàng / hồ sơ, phiếu chi phí nháp / chờ duyệt, phiếu xuất kho nháp); 1–200 dòng; WBS thuộc dự án và đang dùng; mã chi phí đang dùng; không trùng (WBS, mã); RATIO tổng 100; VALUE tổng = chi phí thực hiện, không có thì cam kết, chưa ghi sổ thì giá trị chứng từ. Thay phân bổ đang áp dụng cần lý do và số phiên bản đang xem (khác → 409). Mọi thao tác ghi nhật ký kiểm toán.
- **WBS trên sổ**: `LedgerPosting` thêm `WbsItemId`; nghiệm thu ghi WBS của phiếu, phiếu kho ghi WBS của phiếu; dòng đảo chép WBS của dòng gốc. Dòng sổ cũ không sửa.
- **Chính sách BLOCK**: trước khi ghi sổ (duyệt đơn hàng / hợp đồng / phát sinh / nghiệm thu / quyết toán, ghi sổ hóa đơn / phiếu chi phí / phiếu kho) chi phí dương không có WBS bị từ chối (*WBS_REQUIRED*) trừ khi chứng từ (hoặc hợp đồng của nó) có phân bổ đang áp dụng mà **mọi** dòng đều có WBS. Chi phí thiết bị, nhân công, phiếu chi khác, khấu hao không bị chặn (ghi theo phát sinh) – hiện ở danh sách *Chưa phân bổ*. WARN: cảnh báo trên thẻ, không chặn. ALLOW: không cảnh báo.
- **Báo cáo đọc số đã phân bổ**: 5D BIM (theo WBS), báo cáo ngân sách – cam kết – thực hiện (theo mã chi phí; *đã chi* vẫn theo mã của dòng sổ), ngân sách còn lại của dự báo dòng tiền. Tổng không đổi.
- **Quyền**: xem = `fin.ledger.view`, phân bổ / chính sách = `fin.budget.manage` (không thêm quyền mới), luôn kèm phạm vi dự án.
- **Giới hạn / để sau**: phân bổ theo từng dòng và cờ `IsCostBearing` đã làm ở V069; chính sách vượt ngân sách → V064; phương pháp EAC mặc định → V065.

### V064 – Ngân sách WBS × CBS, phân kỳ, từ dự toán / Excel, chính sách vượt ngân sách (đã làm)
- **Bảng** `fin.BudgetLinePeriod` (`BudgetLineId`, `PeriodMonth` ngày 1 của tháng, `Amount` ≥ 0) – phân kỳ tùy chọn, tổng ≤ dòng, phần còn lại = *chưa phân kỳ*. `fin.ProjectCostPolicy.BudgetOverrunRule` NONE / WARN / BLOCK (mặc định NONE = như trước).
- **Dòng ngân sách** = (mã chi phí, hạng mục WBS hoặc *toàn dự án*), không trùng; giao diện cũ gửi `wbsItemId` null và không giữ phân kỳ – đã nâng cấp để không xóa WBS / phân kỳ khi sửa.
- **Lập ngân sách**: thủ công; *từ dự toán đã duyệt* (chi phí trực tiếp; dòng dự toán nếu có, nếu không thì dòng BOQ của dự toán trừ SECTION – ứng dụng hiện chưa ghi `est.EstimateLine`; gộp theo mã chi phí × WBS của dòng BOQ; dòng chưa gắn mã cần mã mặc định); *nhập Excel* (kiểm tra cả tệp trước, có lỗi không ghi; mẫu = tệp xuất). Mọi cách chỉ ghi vào **bản nháp**; bản đã duyệt không sửa – điều chỉnh = bản REVISED chép dòng + phân kỳ của bản hiện hành. *Từ BOQ thi công* chờ V066 (BOQ thi công).
- **Bốn trạng thái yêu cầu**: ban đầu = ORIGINAL; điều chỉnh = REVISED; được duyệt = APPROVED; hiện hành = IsCurrent (không đổi mô hình).
- **Vượt ngân sách**: NONE không kiểm tra; WARN đánh dấu dòng (Kiểm soát chi phí) khi EAC > ngân sách hoặc cam kết > ngân sách; BLOCK thêm kiểm tra trước khi ghi **cam kết** (đơn hàng, hợp đồng, phát sinh): cam kết hiện có + mới của mã chi phí (sau phân bổ) hoặc của cả dự án > ngân sách hiện hành → 422 *BUDGET_EXCEEDED* (nêu mã chi phí). Số so đã quy đổi VND. Chưa có ngân sách duyệt → không kiểm tra. Chi phí thực hiện (nghiệm thu, kho, hóa đơn…) không bị chặn để không làm kẹt hiện trường; chúng hiện trên cảnh báo.

### V065 – Dự báo theo WBS, EAC, Kiểm soát chi phí (đã làm)
- `fin.CostForecast` thêm `WbsItemId`, `Method` (MANUAL / REMAINING_QTY), `RemainingQuantity`, `UnitCost`; khóa (dự án, mã chi phí, WBS, ngày). `fin.ProjectCostPolicy.EacMethod` COMMITTED / BUDGET_REMAINING / CPI (mặc định COMMITTED – đúng cách tính cũ).
- **EAC từng dòng (WBS × mã chi phí)**: có dự báo (bản mới nhất) → EAC = thực hiện + ETC; không thì theo phương pháp dự án: COMMITTED = max(cam kết, thực hiện); BUDGET_REMAINING = max(ngân sách, cam kết, thực hiện); CPI = max(ngân sách × thực hiện / EV, cam kết, thực hiện) với EV = ngân sách × % tiến độ WBS, CPI = EV / thực hiện – thiếu tiến độ / chưa có chi phí thì như BUDGET_REMAINING. ETC = EAC − thực hiện; chênh lệch = ngân sách − EAC. (Thiết kế ban đầu đặt BUDGET_REMAINING / CPI là phương pháp của *dự báo*; khi làm chuyển thành phương pháp *mặc định của dự án* để mọi dòng có EAC mà không phải nhập dự báo.)
- **Kiểm soát chi phí** (`/cost-control`): ngân sách hiện hành, cam kết / thực hiện sau phân bổ V063, đã chi theo dòng sổ, dự báo, tiến độ WBS; bảng tháng kế hoạch (phân kỳ) – thực hiện; drill-down tới bút toán. Báo cáo chi phí cũ theo mã chi phí nay tính từ cùng dữ liệu (gộp các dòng) – số không đổi (có kiểm thử so sánh).
- **Quyền**: xem = `fin.report.view`, bút toán = `fin.ledger.view`, ngân sách / dự báo / chính sách = `fin.budget.manage`; không thêm quyền.

### V066 – Tách cấu trúc thương mại / thi công + Mapping (đã làm)
- **Thi công**: `BoqType = 'CONSTRUCTION'` (bắt buộc thuộc dự án; không đổi qua lại với loại thương mại khi tạo phiên bản). Dòng BOQ của dự án có `WbsItemId` (WBS cùng dự án, đang dùng) – sửa / thêm dòng trên màn hình BOQ. Dự toán thi công = dự toán (BUDGET / REVISED) lập trên BOQ thi công; ngân sách lấy *từ dự toán* như V064 (không thêm chức năng trùng).
- **Thương mại**: dòng của BOQ `CONTRACT` hoặc BOQ được hợp đồng doanh thu (`Direction = REVENUE`) trỏ tới, đã duyệt / khóa; phát sinh doanh thu đã duyệt (`ctr.VariationLine.BoqItemId`).
- `est.BoqMapping` (đầu phiên bản: `VersionNo`, `Status` DRAFT / PENDING_APPROVAL / APPROVED / SUPERSEDED / CANCELLED, `EffectiveDate`, `Reason`, `WorkflowInstanceId`, `ApprovedAt`; mỗi dự án tối đa một bản APPROVED và một bản nháp / chờ duyệt) + `est.BoqMappingLine` (`CommercialBoqItemId` → đúng một đích: `ConstructionBoqItemId` hoặc `WbsItemId`; `Method` RATIO (0 < % ≤ 100) / VALUE / QUANTITY × đơn giá thương mại). Một dòng thương mại → nhiều công việc; nhiều dòng → một công việc; tổng liên kết của một dòng ≤ giá trị dòng (máy chủ kiểm tra khi lưu và khi trình).
- **Quy trình**: lập phiên bản (trống hoặc chép bản hiện hành – mỗi dòng tự chuyển sang dòng BOQ mới nhất qua `SourceItemId`) → sửa nháp (khóa lạc quan) → trình BOQ_MAPPING (quy trình mặc định *Ban lãnh đạo*) → duyệt: bản cũ SUPERSEDED, bản mới APPROVED; từ chối → CANCELLED; trả lại / hủy trình → DRAFT. **Giá trị hợp đồng, BOQ, dự toán, ngân sách không bị sửa bởi liên kết.**
- **Cảnh báo (tính khi đọc, không lưu)**: chưa có liên kết; BOQ thương mại / thi công có phiên bản mới; WBS ngừng dùng; dòng thi công chưa có WBS; dòng thương mại chưa liên kết; phát sinh doanh thu được duyệt sau bản liên kết hiện hành (kèm danh sách WBS bị ảnh hưởng); dự toán thi công mới được duyệt sau ngân sách hiện hành.
- **Lợi nhuận hai cấu trúc** (`/profitability`, quyền `fin.profit.view`): doanh thu dòng thương mại → WBS theo liên kết hiện hành; phát sinh trên dòng theo cùng tỷ lệ; chi phí (ngân sách, cam kết, thực tế, ETC, EAC) từ Kiểm soát chi phí V065. Theo WBS, theo dòng thương mại (EAC của WBS chia theo doanh thu), theo hợp đồng doanh thu. Doanh thu dự án dùng sổ doanh thu (hợp đồng + phát sinh) nếu có, không thì tổng BOQ; chênh lệch và phần chưa liên kết được cảnh báo, không bị ẩn.
- **Change Order** (`/change-orders`): một danh sách phát sinh (doanh thu / chi phí, cần `ctr.contract.view`), phiên bản BOQ thương mại / thi công, dự toán, phiên bản ngân sách (cần `fin.budget.view`), phiên bản liên kết.
- **Quyền**: xem = `est.boq.view`, lập / sửa / trình = `est.boq.manage`, lợi nhuận = `fin.profit.view`; luôn trong phạm vi dự án. Không thêm quyền mới.
- **Giới hạn**: chi phí chung / gián tiếp / dự phòng chưa phân bổ nằm ở dòng *Chưa có WBS* cho tới khi dùng *Phân bổ chi phí chung* (V069); lợi nhuận theo *giai đoạn* = gộp WBS cấp trên trên màn hình (bảng có cột cấp).

### V067 – Quyết toán chi phí theo WBS (đã làm)
- `fin.CostSettlement` + `fin.CostSettlementLine`: quyết toán một hạng mục WBS (gồm mọi hạng mục con – công việc / hạng mục / giai đoạn đều là nút WBS) hoặc toàn dự án, tại ngày chốt. Bản nháp tính trực tiếp từ Kiểm soát chi phí (V065, sau phân bổ V063); khi **trình** số liệu WBS × mã chi phí (ngân sách, cam kết, thực hiện, đã trả, ETC, EAC, chênh lệch) được chốt vào dòng, không đổi theo chứng từ sau đó. Truy ngược chứng từ (PO, hợp đồng, hóa đơn, phiếu chi, nghiệm thu, bút toán) qua *Kiểm soát chi phí → bút toán của ô* (V065) – không thêm bảng liên kết trùng.
- **Quy trình** COST_SETTLEMENT (mặc định *Ban lãnh đạo*): duyệt → APPROVED; từ chối / trả lại / hủy trình → DRAFT. **Mở lại**: đề nghị có lý do → REOPEN_PENDING (vẫn khóa) → duyệt → REOPENED; từ chối → APPROVED. Một phạm vi đang mở / đã quyết toán không chồng lên phạm vi cha / con khác (`SETTLEMENT_OVERLAP`).
- **Khóa chi phí**: cổng chính sách V063 (`CostPolicyGate`) từ chối chứng từ chi phí mới (duyệt PO, hợp đồng, hóa đơn, phiếu chi…) có WBS đích nằm trong phạm vi đã quyết toán; đích = phân bổ riêng của chứng từ, nếu không có thì WBS trên sổ, nếu không thì phân bổ của hợp đồng. Lưu / hủy phân bổ chi phí chạm WBS đã quyết toán cũng bị từ chối (`WBS_SETTLED`). Dự án đã quyết toán toàn bộ: mọi chi phí mới bị từ chối.
- **Cảnh báo** khi xem: cam kết còn chưa thực hiện, còn chi phí dự báo (ETC), chưa thanh toán hết, chi phí chưa có WBS (phạm vi dự án), vượt ngân sách, chi phí ghi sau ngày duyệt.
- **Quyền**: xem `fin.report.view`, lập / trình / hủy / đề nghị mở lại `fin.budget.manage`; luôn trong phạm vi dự án. Không thêm quyền mới.

### V069 – Phân bổ theo dòng, hạng mục không nhận chi phí, mẫu mã WBS, phân bổ chi phí chung, kéo thả (đã làm)
- **Phân bổ theo dòng**: `fin.CostAllocation.SourceLineId` (NULL = cả chứng từ). Một dòng đã ghi sổ của đơn hàng, hóa đơn, phiếu kho… có phân bổ riêng; phân bổ riêng của dòng **thay** phân bổ chung của chứng từ cho dòng đó, các dòng khác vẫn theo phân bổ chung (`fin.fn_ProjectCostAllocated`: ưu tiên dòng → chứng từ → hợp đồng → WBS trên chứng từ; nhãn *Phân bổ theo dòng*). Chỉ phân bổ dòng sau khi chứng từ đã ghi sổ; VALUE phải bằng số tiền của dòng; hợp đồng chỉ phân bổ theo cả chứng từ (nghiệm thu / phát sinh / quyết toán kế thừa). Phiên bản, lý do, hủy giống phân bổ chứng từ.
- **Hạng mục không nhận chi phí** (`prj.WbsItem.IsCostBearing`, mặc định 1 – dữ liệu cũ không đổi): nút trên cây WBS. Hạng mục nhóm đặt 0 thì không chọn được khi phân bổ, và chi phí ghi sổ nêu thẳng hạng mục đó (phiếu kho, nghiệm thu) bị từ chối `WBS_NOT_COST_BEARING` (kiểm tra trong `CostPolicyGate`, cùng chỗ với WBS_REQUIRED / WBS_SETTLED). Chi phí đã có trên hạng mục giữ nguyên.
- **Mẫu mã WBS của công ty** (`prj.WbsSetting.CodePattern`, *Mẫu mã* trên thanh công cụ WBS, quyền `prj.wbs.manage`): `{PROJECT}`, `{L1}`…`{L10}` có độ dài số `:000`; gợi ý mã dùng mẫu của **công ty sở hữu dự án**, cấp sâu hơn mẫu quay về *mã cha + .NN*; mã đã có không đổi.
- **Phân bổ chi phí chung** (`POST /cost-allocation/spread`): chứng từ có chi phí **hoàn toàn** chưa phân bổ WBS (chi phí chung, gián tiếp, dự phòng ghi không WBS) chia cho các hạng mục theo **ngân sách hiện hành** hoặc **chi phí trực tiếp đã thực hiện** (trừ mã chi phí INDIRECT); lọc loại chứng từ, chỉ mã gián tiếp, khoảng ngày, tối đa 500 chứng từ / lần. Luôn xem trước; áp dụng cần lý do, mỗi chứng từ thành một phân bổ FACTOR (sửa / hủy được sau); hạng mục đã quyết toán và hạng mục không nhận chi phí bị loại; chứng từ lỗi được *Bỏ qua* kèm lý do, phần còn lại vẫn phân bổ.
- **Kéo thả** trên cây WBS: thả lên một hạng mục = làm con cuối cùng của hạng mục đó (cả nhánh, cấp tính lại); vùng *Thả vào đây để đưa … lên cấp gốc* dưới cây khi kéo hạng mục con. Dùng cùng API `wbs/move` và cùng điều kiện với nút *Chuyển* (giữ nút lên / xuống / chuyển cho bàn phím).
- Rollback: `V069__cost_allocation_lines.down.sql` từ chối (THROW 50069) khi đã có phân bổ theo dòng; nếu không: khôi phục hàm V063, bỏ cột / chỉ mục, mất cờ *không nhận chi phí* và mẫu mã.

### Report Studio / AI (đã làm cùng V067)
- View: `rpt.vw_ProjectCostControl` (dự án × WBS × mã chi phí × ngân sách / cam kết / thực hiện / đã trả / ETC + cờ đã quyết toán; EAC, chênh lệch là chỉ số tính trong báo cáo), `rpt.vw_ProjectCostMonthly`, `rpt.vw_BoqMapping`, `rpt.vw_ProjectProfitability`, `rpt.vw_CostSettlement`; đăng ký nguồn, trường, mô tả, vai trò trường, nối với nguồn `PROJECT`, liên kết chiều; chạy dưới `conbase_report_reader` và phạm vi dự án như các view hiện có.
- Công cụ AI chỉ đọc (Đọc / Tra cứu, kiểm tra quyền và phạm vi dự án ở máy chủ): `fin.cost_control_wbs` (ngân sách / cam kết / thực tế / EAC theo WBS × mã chi phí, xếp hạng vượt), `fin.eac_delay_scenario` (chậm N tháng → chi phí theo thời gian `IsTimeRelated`, EAC, lợi nhuận), `fin.profit_by_wbs` (cần `fin.profit.view`), `fin.cost_settlements`. Mọi thay đổi ngân sách / hợp đồng / thanh toán / quyết toán vẫn qua màn hình và quy trình duyệt.
- **Kịch bản chậm tiến độ** (`/cost-control/delay-scenario`, thẻ trong tab Tài chính): mức chi phí / tháng của mỗi mã theo thời gian = thực hiện 3 tháng gần nhất ÷ 3, nếu không có thì ngân sách ÷ số tháng kế hoạch; là ước tính, có ghi chú cơ sở.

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
| Dashboard chi phí | Report Studio – mẫu *Kiểm soát chi phí theo WBS* (`COST_WBS`, V068) dựng từ view V067 – **đã làm** |

---

## 6. Lộ trình triển khai đề xuất (mỗi bước: migration + rollback + kiểm thử + tài liệu + commit riêng)

| Bước | Nội dung | Ảnh hưởng nghiệp vụ hiện tại |
|---|---|---|
| 1 | V060 sửa A1, V061 CBS mở rộng, V062 WBS Builder (trạng thái, chuyển / sắp xếp, mẫu, sao chép, BOQ, Excel, baseline) – **đã làm** | Thấp; A1 thay đổi cách ghi chi phí hóa đơn thầu phụ từ bản này trở đi |
| 2 | V063: phân bổ chi phí theo WBS / CBS (có phiên bản, áp khi đọc), WBS trên sổ, chính sách thiếu WBS – **đã làm** | Thấp – sổ chi phí / sổ cái không đổi; mặc định chỉ cảnh báo, BLOCK do dự án tự bật |
| 3 | V064–V065: ngân sách WBS × CBS phân kỳ / nhập Excel / từ dự toán, chính sách vượt ngân sách, dự báo theo WBS, EAC, màn hình Kiểm soát chi phí – **đã làm** | Thấp – mặc định NONE / COMMITTED giữ cách tính cũ |
| 4 | V066: BOQ thi công, mapping, lợi nhuận hai cấu trúc, Change Order – **đã làm** | Thấp – BOQ / dự toán / hợp đồng cũ giữ nguyên; liên kết chỉ đọc doanh thu |
| 5 | V067: quyết toán chi phí WBS / dự án (khóa chi phí, mở lại có duyệt), 5 nguồn Report Studio, 4 công cụ AI, kịch bản chậm tiến độ – **đã làm** | Thấp – chưa có quyết toán thì không chặn gì; view chỉ đọc |
| 6 | V068: chiều WBS + 13 chỉ số chi phí cho Report Studio, mẫu dashboard *Kiểm soát chi phí theo WBS*, kiểm thử nghiệm thu, E2E toàn luồng – **đã làm** | Không – chỉ thêm dữ liệu hệ thống của lớp ngữ nghĩa |

Kịch bản kiểm thử bắt buộc của yêu cầu (hai dự án hai cây WBS khác nhau; mẫu WBS; ngân sách WBS × CBS; một hợp đồng → nhiều công việc; nhiều hợp đồng → một công việc; nhập / xuất kho đúng thời điểm; nghiệm thu nhiều đợt; nhân công; điều chỉnh ngân sách; EAC; chống trùng; phân quyền / nhật ký; Commercial BOQ 5 dòng ↔ WBS 20 dòng; 1 → 4; 2 → 1; công việc chưa mapping; chi phí chung chưa phân bổ; phụ lục tăng giá trị; đổi dự toán không đổi hợp đồng) được viết thành kiểm thử tích hợp ở bước tương ứng.

**Đối chiếu kịch bản → kiểm thử (Conbase.Tests/Integration):**
- Hai dự án hai cây WBS khác nhau; nhập kho không ghi chi phí, xuất kho ghi thực hiện **một lần** đúng WBS và đúng ngày phiếu; hoàn trả từ công trình giảm chi phí; WBS của dự án khác bị từ chối – `CostAcceptanceTests.Material_is_committed_at_the_order_and_incurred_once_at_the_issue_on_its_wbs_in_its_own_project`.
- Nhân công nhập chưa có WBS rồi phân bổ 70 / 30 (tổng không đổi); hai hợp đồng thầu phụ → một WBS; nghiệm thu nhiều đợt; nhật ký kiểm toán phân bổ / nhập nhân công – `CostAcceptanceTests.Labour_is_split_after_import_and_several_contracts_add_up_on_one_wbs_with_an_audit_trail`.
- Mẫu WBS, sao chép, Excel, ngừng dùng – `WbsBuilderTests`; CBS – `CostCodeTests`; phân bổ, chính sách thiếu WBS, một hợp đồng → nhiều công việc – `CostAllocationTests`; ngân sách WBS × CBS, điều chỉnh, phân kỳ, EAC, chống trùng – `CostControlTests`; BOQ 5 ↔ WBS 20, 1 → 4, 2 → 1, chưa liên kết, phụ lục tăng giá trị, đổi dự toán không đổi hợp đồng – `BoqMappingTests`; quyết toán, khóa, mở lại, dashboard `COST_WBS` – `CostSettlementTests`; quyền / phạm vi dự án có trong từng lớp.
- Giao diện: E2E `web/e2e/project-cost.e2e.cjs` (lập → trình → duyệt quyết toán, đơn hàng vào WBS đã khóa bị từ chối, mở lại có lý do, kịch bản chậm tiến độ, dashboard mẫu, điện thoại không tràn ngang).
