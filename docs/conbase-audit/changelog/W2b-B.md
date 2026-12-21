# W2b-B – Hàng giao thẳng ghi chi phí khi xác nhận, chênh lệch giá của hàng còn tồn, giữ chỗ tồn một phần, đối chiếu 3 chiều

Phạm vi: các quyết định BAD-021 (P04), BAD-022 (P05), BAD-023 (P06) của chủ sản phẩm (21/12/2026) và lỗi AQ-04-01.
Migration: `V118__drop_ship_cost_stock_revaluation.sql`; rollback `database/rollback/V118__drop_ship_cost_stock_revaluation.down.sql`.
Không sửa V001–V113. Bút toán đã ghi không bị viết lại: hành vi mới áp dụng cho chứng từ mới (xác nhận giao thẳng mới, quyết toán mới, phiếu nhập mới).

Test mới / sửa (xUnit, `tests/Conbase.Tests/Integration`):

| Test | Trên mã cũ (FAIL) | Sau sửa |
|---|---|---|
| `PurchaseCostLedgerTests.BAD021_drop_ship_is_costed_when_the_site_confirms_it_and_settlement_posts_only_the_difference` | 404 "Không tìm thấy API." (chưa có bước xác nhận) | PASS |
| `PurchaseCostLedgerTests.BAD022_price_variance_splits_between_stock_still_on_hand_and_cost_of_goods_issued` (thay W2_03_3) | `Assert.Contains()` – cảnh báo cũ "ghi toàn bộ vào chi phí", không có phần tồn kho / phần chi phí | PASS |
| `PurchaseCostLedgerTests.W2_03_1_…` (cập nhật kỳ vọng theo BAD-022) | Expected 0, Actual −1.000.000 (chênh lệch của hàng còn tồn ghi vào INCURRED) | PASS |
| `ProcurementCostIntegrityTests.M02_M06_…` (cập nhật kỳ vọng theo BAD-022) | Expected 0, Actual −300.000 | PASS |
| `PoMatchingTests.AQ0401_confirmed_drop_ship_counts_as_delivered_in_the_three_way_match` | 404 "Không tìm thấy API." | PASS |
| `StockIssueRequestTests.BAD023_partial_reservation_is_not_topped_up_and_the_requester_is_told_once_per_receipt` | FAIL – không có thông báo `PR_SHORTFALL` nào (thông điệp chi tiết không được lưu lại lúc chạy) | PASS |
| web `appendixDelivery.test.tsx` – "BAD-021: the site confirms an open delivery…" | (mới, cùng lúc với giao diện) | PASS |

Chạy lại (không chạy cả bộ – máy dùng chung): PurchaseCostLedgerTests, ProcurementCostIntegrityTests, CostControlEacTests, StockIssueRequestTests,
InventoryQcTests, InventoryQcConditionTests, InventoryConcurrencyTests, OperationsTests, SupplierSettlementTests, PoMatchingTests, ApInvoiceLineTests,
CarbonDirectDeliveryTests, PriceAppendixDeliveryTests, GlStockReconciliationTests, GlFxStockTests, GlPostingRulesTests, PrStockCheckTests,
UomConversionReceiptTests, StockSerialTests, SchemaGuardTests, SqlCompatTests: **76/76 PASS** ở chế độ thường và **76/76 PASS** với
`CONBASE_TEST_SQLCOMPAT=legacy`.
Web: `npx tsc --noEmit -p tsconfig.app.json` – chỉ còn 1 lỗi có sẵn từ trước ở `src/__tests__/w2InventoryProject.test.tsx` (kiểm trên bản HEAD chưa sửa:
cùng 1 lỗi), không có lỗi mới; `-p tsconfig.node.json` sạch. Vitest: appendixDelivery, supplierSettlement, poMatching, portalDeliveries,
procurement – 29/29 PASS.

## 1. BAD-021 – Hàng giao thẳng công trường ghi chi phí thực hiện khi công trường xác nhận

**Trước:** (W2-03) hàng giao thẳng không có bước xác nhận; chi phí chỉ được ghi khi **quyết toán đơn hàng**, suy ra từ số lượng hóa đơn ghép vượt số
lượng nhập kho. Trước khi quyết toán, dự án thiếu chi phí thực hiện đã phát sinh; kho vẫn nhận phiếu nhập cho chính số lượng đó (đếm hai lần nếu thủ
kho nhập sau).

**Sửa:**
- **Bước xác nhận dùng lại chứng từ có sẵn** – đợt giao hàng của đơn (`pur.Delivery`, V034), không tạo loại chứng từ song song:
  `POST /api/purchase-orders/{id}/direct-deliveries` `{ deliveryId?, date?, note?, lines: [{ poLineId, quantity }] }`.
  - Có `deliveryId`: xác nhận đợt giao đang mở (chưa có phiếu nhập / phiếu nhập nháp); không gửi dòng → lấy số lượng kế hoạch của đợt.
  - Không có `deliveryId`: hệ thống lập một đợt giao cho lần xác nhận (số GH-xx tiếp theo).
  - Đợt giao chuyển `DELIVERED`, `DirectToSite = 1`, `ConfirmedBy/ConfirmedAt`, `ActualDate` = ngày nhận; dòng ghi `DirectQuantity`.
- **Quyền:** `inv.stock.post` (người ghi sổ phiếu nhập của dự án) + quyền truy cập dự án, kiểm ở máy chủ. TenantId / CompanyId lấy từ danh tính.
- **Số lượng:** khóa đơn và các dòng đơn (UPDLOCK); không vượt phần chưa giao = SL đặt − (nhập − trả) − đã xác nhận giao thẳng → `QTY_EXCEEDS_PO`.
- **Chi phí:** ghi ngay `INCURRED`, nguồn mới `PO_DELIVERY` (SourceId = đợt giao, SourceLineId = dòng đơn), giá trị = SL × đơn giá đơn hàng, CBS của
  dòng đơn, đối tác = NCC, ngày ghi = ngày nhận (kỳ phải mở). Đơn ngoại tệ quy đổi như mọi chứng từ (`FxContextAsync` nhánh PO_DELIVERY).
  Cam kết (COMMITTED) **giữ nguyên** đến quyết toán – nhóm cam kết EAC: `CostControlRepository.CommitmentPools` nối PO_DELIVERY về đơn qua
  `pur.Delivery.PoId`, cùng nhóm `M:{vật tư}` với dòng đơn, nên EAC = cam kết mở + thực hiện không đếm hai lần.
  Phân bổ WBS: `fin.fn_ProjectCostAllocated` (V118, ALTER) cho PO_DELIVERY kế thừa phân bổ của đơn hàng như PO_SETTLEMENT.
- **Kho từ chối nhập lại:** `ValidateDocAsync` → `PO_LINE_DIRECT_DELIVERED` khi phần vượt là do đã xác nhận giao thẳng; `AddPoReceivedAsync` (chốt chặn
  cuối trong UPDATE) cộng cả SL giao thẳng; phiếu nhập lập từ đơn chỉ gợi ý phần còn lại; lập đợt giao chỉ cho xếp phần còn lại.
- **Trạng thái đơn:** giao thẳng đã xác nhận tính như đã giao → `RECEIVED` / `PARTIALLY_RECEIVED` (cả khi xác nhận lẫn khi ghi sổ phiếu nhập);
  đợt giao mở không còn gì để giao tự đóng như cũ.
- **Quyết toán chỉ ghi chênh lệch:** `SettleLedgerAsync` không ghi lại giá trị hàng giao thẳng đã xác nhận (`DirectConfirmedValue` chỉ tham gia
  điều chỉnh cam kết và phân bổ chênh lệch). Hàng giao thẳng **không** xác nhận (đơn cũ / quy trình W2-03) vẫn ghi lúc quyết toán – giữ để dữ liệu cũ
  quyết toán được.
- Thông báo thủ kho kho giao hàng và người lập đơn; nhật ký `CONFIRM_DIRECT`.
- Web: nút "Xác nhận giao thẳng" trên đợt giao đang mở (tab Lịch giao hàng của đơn), nhãn "Giao thẳng công trường", người / thời điểm xác nhận;
  vị thế quyết toán hiển thị "giao thẳng đã xác nhận (đã ghi chi phí)"; nguồn sổ `PO_DELIVERY` = "Hàng giao thẳng công trường".

**Test:** BAD021 – bê tông 30 m³ giao thẳng 20 (chi phí 30tr ngay, cam kết vẫn 51tr), xác nhận thêm 11 bị từ chối, phiếu nhập 15 bị từ chối
`PO_LINE_DIRECT_DELIVERED`, phiếu từ đơn chỉ gợi ý 10, đơn `RECEIVED`; giảm giá 510.000 → quyết toán chỉ ghi −450.000 / −60.000 (cam kết và thực hiện);
INCURRED = COMMITTED = EAC = 50,49tr; `PoReconciled`.

## 2. BAD-022 – Chênh lệch giá hóa đơn: phần hàng còn tồn điều chỉnh giá trị tồn kho

**Trước:** (W2-03) toàn bộ chênh lệch (hóa đơn − giá đơn) ghi `INCURRED` khi quyết toán, kể cả phần của hàng còn trong kho; giá trị tồn giữ giá đơn,
chỉ cảnh báo người dùng.

**Công thức (mỗi dòng đơn, tiền của đơn):**

```
Hàng (GoodsValue)   = nhập ròng × giá đơn + giao thẳng chưa xác nhận × giá đơn + giao thẳng đã xác nhận × giá đơn
V                   = Σ hóa đơn đã ghi sổ (trước VAT) − Σ GoodsValue             (giảm giá, chênh giá hóa đơn, dòng điều chỉnh của đơn)
V_dòng              = V × GoodsValue_dòng / Σ GoodsValue   (làm tròn 2 số, dòng cuối nhận phần dư – như V104)
SL còn tồn          = min(nhập ròng, tồn hiện có của vật tư ở các kho đã nhận dòng đơn ÷ hệ số quy đổi)
Tỷ lệ tồn           = min(1, SL còn tồn / (nhập ròng + SL giao thẳng))         (= SL tồn / nhập ròng × giá trị nhập / GoodsValue)
Phần tồn kho        = round(V_dòng × Tỷ lệ tồn, 2)          → chứng từ kho REVALUATION (điều chỉnh giá trị tồn)
INCURRED (PO_SETTLEMENT) = giao thẳng chưa xác nhận × giá đơn + V_dòng − phần tồn kho đã áp dụng
COMMITTED (PO_SETTLEMENT) = GoodsValue + V_dòng − cam kết của dòng
```

- **Điều chỉnh tồn theo phương pháp giá của kho (bình quân gia quyền di động theo kho / vật tư / lô):** chứng từ mới `REVALUATION` (tiền tố PDG,
  không do người dùng tạo), một chứng từ mỗi kho, ghi sổ ngay. Phần tồn kho của dòng chia cho các số dư của vật tư ở các kho đã nhận dòng theo số lượng;
  mỗi số dư: `TotalValue += Δ`, `AvgUnitCost = TotalValue / Quantity` (giữ SL QC-hold); sổ kho `inv.StockLedger` một dòng SL vào = SL ra = 0,
  ValueIn / ValueOut = Δ – nên giá trị số dư luôn bằng sổ kho, và lần xuất sau mang giá mới vào chi phí dự án.
  Không để giá trị tồn âm: phần không áp dụng được quay về INCURRED. Đơn ngoại tệ quy đổi theo tỷ giá ngày quyết toán (thiếu tỷ giá → `FX_RATE_MISSING`).
- **Sổ cái:** `STOCK_DOC` REVALUATION = Nợ/Có tài khoản vật tư (MATERIAL) đối ứng "hàng mua chưa có hóa đơn" (GRNI) của NCC – chuyển phần chênh lệch
  hóa đơn đã để lại trên GRNI vào giá trị tồn.
- **Cảnh báo trước khi duyệt** (`SettlementWarningsAsync`) dùng cùng hàm `SupplierSettlementMath.Split`: nêu phần điều chỉnh tồn và phần vào chi phí
  (ước tính tại thời điểm xem; khi duyệt tính lại).
- **Vì sao không tách chính xác được, và vì sao tách theo số lượng:** tồn là bình quân gia quyền theo kho / vật tư / lô, trộn hàng của nhiều đơn và
  hàng chuyển kho; sổ kho không lưu lớp giá theo đơn (FIFO), nên không biết đơn vị nào đang tồn thuộc đơn này. Quyết định cho phép tách theo SL đã xuất /
  còn lại của dòng đơn; SL còn lại được ước bằng tồn hiện có ở các kho đã nhận dòng (chặn trên bởi SL nhập ròng) – cách của SAP với chênh lệch giá
  hóa đơn trên giá bình quân di động (phần có tồn vào giá trị tồn, phần còn lại vào chi phí).

**Test:** BAD022 – gạch 100 × 100.000, giảm giá 1tr, xuất 40, còn 60: cảnh báo nêu −600.000 (tồn) và −400.000 (chi phí); quyết toán INCURRED −400.000;
số dư (60; 5.400.000; 90.000/viên) = sổ kho; chứng từ REVALUATION POSTED (0; 0; −600.000); xuất hết 60 → INCURRED = COMMITTED = EAC = 9tr.
W2_03_1 và M02_M06 cập nhật theo đúng quyết định (hàng còn tồn → INCURRED PO_SETTLEMENT = 0, giá trị tồn giảm; khi xuất vào chi phí).

## 3. BAD-023 – Giữ chỗ tồn một phần không tự bổ sung; báo người lập khi có hàng nhập kho cấp

**Trước:** đề nghị cấp vật tư (STOCK_ISSUE) được giữ chỗ một phần lúc duyệt; hàng về sau không ai được báo.

**Sửa:** giữ chỗ **không** được bổ sung tự động (không tranh chấp hàng mới giữa các đề nghị). Sau khi ghi sổ chứng từ **nhập** vào kho
(RECEIPT, TRANSFER_IN, RETURN_FROM_SITE), với mỗi đề nghị STOCK_ISSUE đã duyệt có kho cấp = kho đó và còn thiếu chưa giữ chỗ
(SL đề nghị − đã xuất − đang giữ > 0) cho vật tư vừa nhập: gửi thông báo (cơ chế `NotifyOnceAsync` có sẵn, nhóm "PURCHASE") cho người lập đề nghị,
**một lần mỗi chứng từ nhập** (khóa `PR_SHORTFALL:{đề nghị}:{chứng từ}`), nêu vật tư, SL nhập, SL còn thiếu. Không cần migration.

**Test:** BAD023 – giữ 40/60; nhập kho khác hoặc vật tư khác → không báo; nhập 30 xi măng → đúng 1 thông báo cho người lập (tiêu đề có số đề nghị,
nội dung có số phiếu và "20"); giữ chỗ vẫn 40; lần nhập thứ hai → thông báo thứ hai.

## 4. AQ-04-01 – Đối chiếu 3 chiều tính hàng giao thẳng đã xác nhận

**Trước:** `PoMatchRepository` chỉ tính nhập ròng: đơn giao thẳng có hóa đơn luôn "Hóa đơn vượt hàng nhận".

**Sửa:** giá trị được phép lập hóa đơn = nhập ròng + giao thẳng đã xác nhận (`PoMoneySql.DirectConfirmedSubtotal`) − giảm giá; dòng đối chiếu có
`DirectQuantity`, `DeliveredQuantity`; SL còn lại / hóa đơn vượt tính theo SL đã giao. Cùng định nghĩa dùng cho giá trị chấp nhận (M-03,
`AcceptedSubtotal`), vị thế thanh toán và điều kiện quyết toán. Web hiển thị "+ giao thẳng" trên dòng và trên ô "Thực nhận ròng".

**Test:** AQ0401 – đơn 10 × 500.000 xác nhận giao thẳng 10, hóa đơn 5tr → MATCHED, chênh 0, `directQuantity` 10, có trong danh sách MATCHED.

## Migration V118 và rollback

- `pur.Delivery`: `DirectToSite bit NOT NULL DEFAULT 0`, `ConfirmedBy bigint NULL` (FK `core.AppUser`, chỉ mục lọc `IX_pur_Delivery_ConfirmedBy`),
  `ConfirmedAt datetime2(3) NULL`; CHECK `CK_pur_Delivery_DirectToSite`: giao thẳng ⇒ không có phiếu nhập, trạng thái DELIVERED, có thời điểm xác nhận.
- `pur.DeliveryLine.DirectQuantity decimal(19,6) NULL` (CHECK > 0).
- `inv.StockDocument` CHECK DocType thêm `REVALUATION`.
- `ALTER FUNCTION fin.fn_ProjectCostAllocated`: PO_DELIVERY kế thừa phân bổ của đơn (như PO_SETTLEMENT).
- Không bảng mới (SchemaGuard vẫn 383 bảng). Cú pháp SQL Server 2014 (không CREATE OR ALTER / DROP IF EXISTS / STRING_AGG / JSON …).
- Rollback: **từ chối** (THROW 50118) nếu đã có đợt giao xác nhận giao thẳng, SL giao thẳng, dòng sổ PO_DELIVERY hoặc chứng từ REVALUATION
  (gỡ khi đó làm mất căn cứ chi phí / giá trị tồn); ngược lại gỡ cột / ràng buộc / chỉ mục, trả hàm về nguyên văn V110 và xóa dòng
  `dbo.SchemaVersion` 118 trong một giao dịch. Đã chạy thử trên CSDL trống: migrate → rollback (cột và nhánh PO_DELIVERY biến mất, dòng 119 bị xóa)
  → migrate lại thành công.

## Quyết định nhỏ đã tự chọn (mặc định)

1. Bước xác nhận dùng `pur.Delivery` + quyền `inv.stock.post` (người nhận hàng của dự án), không phải quyền mua hàng.
2. Giao thẳng chưa xác nhận (hóa đơn ghép vượt, quy trình W2-03) vẫn ghi chi phí khi quyết toán – để đơn cũ quyết toán được.
3. Thông báo BAD-023 cho mọi chứng từ nhập (RECEIPT, TRANSFER_IN, RETURN_FROM_SITE), không chỉ phiếu nhập mua.
4. Điều chỉnh tồn chia cho mọi số dư của vật tư ở các kho đã nhận dòng đơn (theo SL), tỷ lệ tồn ước theo tồn hiện có (kiểu SAP).
5. Sổ cái: REVALUATION đối ứng GRNI của NCC, không gắn dự án.
6. Dòng PO_DELIVERY không qua cổng WBS đã quyết toán riêng (như các dòng PO_SETTLEMENT; cổng chính sách chi phí `CostPolicyGate` vẫn áp dụng).

## Rủi ro còn lại

- Ước SL còn tồn dùng tồn hiện có của vật tư ở kho đã nhận – gồm cả hàng của đơn khác cùng vật tư (chặn trên bởi SL nhập ròng của dòng); hàng đã
  chuyển sang kho khác được coi như đã xuất (phần chênh lệch của nó vào chi phí dự án của đơn).
- Hai dòng đơn cùng vật tư cùng kho có thể cùng tính một lượng tồn (mỗi dòng bị chặn bởi SL nhập ròng của chính nó, nhưng tổng có thể vượt tồn thực).
- Hàng giao thẳng đã xác nhận chưa sinh bút toán sổ cái riêng (chỉ sổ chi phí dự án); hóa đơn NCC vẫn ghi GRNI như cũ – kế toán cần đối chiếu GRNI
  của đơn giao thẳng.
- Quyết toán (khóa số dư kho để điều chỉnh) và một phiếu nhập / xuất cùng vật tư ghi sổ đồng thời có thể chờ lẫn nhau; thứ tự khóa chưa được kiểm
  bằng test tải – nếu SQL Server chọn hủy một giao dịch thì giao dịch đó được hoàn nguyên toàn bộ và người dùng thao tác lại.
- Đợt giao đã xác nhận giao thẳng không có thao tác hủy / đảo (chưa có yêu cầu); sai sót xử lý bằng giảm giá / trả hàng khi quyết toán.
