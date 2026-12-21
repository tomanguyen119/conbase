# B. Quản lý dự án, WBS & Hiện trường – Kết quả khảo sát (Agent 02 + Agent 05)

Phạm vi: chỉ đọc mã nguồn thật (`src/`, `database/migrations`, `web/src`, `tests/`). Chưa build, chưa chạy test, chưa chạy DB. Mọi nhận định đều kèm file:dòng. Tài liệu trong `docs/` KHÔNG được dùng làm bằng chứng.

Quy ước trạng thái: **CÓ ĐỦ** / **MỘT PHẦN** / **CHƯA CÓ**.

---

## A. Vòng đời dự án

Trạng thái dự án (`src/Conbase.Domain/Constants.cs:16-35`): `PLANNING, ACTIVE, ON_HOLD, COMPLETED, CLOSED, CANCELLED`.
Các bước chuyển: PLANNING→ACTIVE chỉ qua workflow `PROJECT_ACTIVATION` (`Projects.cs:181-190`, handler `Projects.cs:276-295`); chuyển thủ công `ACTIVE↔ON_HOLD`, `ACTIVE→COMPLETED`, `COMPLETED→CLOSED`, `PLANNING/ON_HOLD→CANCELLED` (`Constants.cs:28-34`), cần quyền `Project.Approve` (`Projects.cs:192-207`).

| Giai đoạn | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|
| Cơ hội (opportunity) | MỘT PHẦN | `Application/Sales/Crm.cs:124-145` (stage, LOST/CANCELLED cần lý do, WON gắn dự án) | Có pipeline; không có bước nghiên cứu/đánh giá Go/No-Go có duyệt. |
| Nghiên cứu/đánh giá, kế hoạch đầu tư | CHƯA CÓ | Không có bảng/service nào (grep "investment plan", "feasibility" không có) | Thiếu hoàn toàn cho mô hình Chủ đầu tư. |
| Đấu thầu → tạo dự án | CÓ ĐỦ | `Sales/Tenders.cs:226-257` (chỉ gói WON mới tạo dự án PLANNING, chốt cơ hội) | – |
| Kế hoạch tổng thể (master plan) | CHƯA CÓ | `prj.Phase` có trong `V002__tables.sql` nhưng KHÔNG có mã nào đọc/ghi (grep `prj.Phase` = 0); `prj.WbsItem.PhaseId` không dùng | Bảng Phase là "bảng chết". Giai đoạn được mô phỏng bằng nút WBS (`NodeType` tự do). |
| Tiến độ (schedule) | MỘT PHẦN | Gantt trên **công việc** (`Work/Gantt.cs`), CPM WBS trong BIM 4D (`Bim/BimEngines.cs:102-195`) | Hai lịch song song không đồng bộ (xem B). |
| WBS | CÓ ĐỦ (cấu trúc) | `Construction/Construction.cs:254-345`, `Construction/WbsBuilder.cs` | Xem mục B. |
| Bố trí nhân sự | MỘT PHẦN | Thành viên dự án + vai trò cố định (`Constants.cs:37-41`, `Projects.cs:209-224`) | Danh sách vai trò hardcode 10 giá trị, không cấu hình; không có kế hoạch nhân lực theo thời gian. |
| Thi công / theo dõi tiến độ | CÓ ĐỦ (cốt lõi) | Nhật ký, báo cáo tiến độ 4-eyes (`Construction.cs:356-478`) | Xem C. |
| Quản lý thay đổi | MỘT PHẦN | Phát sinh hợp đồng `ctr.Variation` (HĐ); không có Change Request phạm vi/tiến độ (grep `ChangeRequest` = 0) | Đổi ngày WBS / Gantt chỉ cần quyền `prj.wbs.manage`/`prj.task.manage`, không có duyệt, kể cả sau khi đã chốt baseline. |
| Nghiệm thu | MỘT PHẦN | `Finance/Acceptance.cs` (WORK/STAGE/SUBCONTRACTOR/INVESTOR, workflow) | Không phân biệt nghiệm thu nội bộ / với TVGS / với CĐT ở mức chữ ký; không gắn với tiến độ đã xác nhận (xem D). |
| Hoàn công (as-built) | CHƯA CÓ | Chỉ có danh mục tài liệu `ASBUILT` (`V002__tables.sql:705`, `Constants.cs:125`) | Không có hồ sơ hoàn công, checklist, trạng thái. |
| Bàn giao | CHƯA CÓ (chỉ hình thức) | Loại mốc `HANDOVER` (`V002:968`), yêu cầu duyệt `HANDOVER` trên cổng CĐT (`V017:278`) | Không có biên bản bàn giao, không ràng buộc với trạng thái dự án, không bảo hành/sửa chữa sau bàn giao. |
| Quyết toán | MỘT PHẦN | Quyết toán HĐ (`Finance/Claims.cs:386-470`, chặn khi còn nghiệm thu mở/chưa thanh toán :456-457), thanh lý (`Liquidation.cs`), quyết toán chi phí WBS/dự án (`Finance/CostSettlement.cs`) | Không có quyết toán dự án hoàn thành (vốn đầu tư) cho CĐT. |
| Đóng dự án | MỘT PHẦN | `ChangeStatusAsync` (`Projects.cs:192-207`) | KHÔNG kiểm tra điều kiện: còn nghiệm thu chờ duyệt, hồ sơ thanh toán, NCR/sự cố mở, chưa quyết toán HĐ / chi phí dự án đều vẫn đóng được. ACTIVE→COMPLETED không yêu cầu tiến độ 100% hay bàn giao. |

---

## B. WBS & Tiến độ

| Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|
| Cấp WBS Project/Phase/WP/Work item/Task | MỘT PHẦN | Cây tự do tối đa 10 cấp (`Construction.cs:337-345`, `WbsBuilder.cs:87`), nhãn `NodeType` tự do 30 ký tự (`Construction.cs:316`) | Số cấp **không cấu hình** (hằng số 10); không có định nghĩa loại cấp theo doanh nghiệp; Task là thực thể riêng (`prj.ProjectTask`) gắn WBS qua `WbsItemId` (`Work/WorkTasks.cs:399`). |
| Mẫu mã WBS cấu hình theo công ty | CÓ ĐỦ | `WbsCodePattern.cs`, `WbsBuilder.cs:117-135`; test `Unit/WbsCodePatternTests.cs` | – |
| Sao chép / mẫu / từ BOQ / Excel | CÓ ĐỦ | `OperationsControllers.cs:113-141` | – |
| Phụ thuộc FS/SS/FF/SF + lag | MỘT PHẦN (trùng lặp) | (1) Công việc: `prj.TaskDependency` (`V085:16-33`, `Gantt.cs:55-100`); (2) WBS: `prj.WbsDependency` chỉ dùng ở BIM (`Bim/BimInsights.cs:76-113`) | **Hai hệ phụ thuộc độc lập**, hai engine CPM; ngày WBS không cuộn lên từ công việc và ngược lại. |
| Đường găng (CPM) | MỘT PHẦN | `Gantt.cs:147-181` (task), `BimEngines.cs:110-195` (WBS) | Tính theo **ngày lịch**, không dùng lịch làm việc V092 (comment `Gantt.cs:58`; `WorkCalendar` chỉ dùng cho workload/timesheet `WorkCalendar.cs:10-12`). Gantt giới hạn 2000 công việc (`Gantt.cs:250`). |
| Baseline | MỘT PHẦN | `prj.WbsBaseline` + `WbsBaselineItem` + `TaskBaselineItem` (`V062:76-100`, `V085:44-58`), so sánh `WbsBuilder.cs:605-640` | Có nhiều baseline; không có baseline chi phí/khối lượng gắn cùng; không có quy trình duyệt baseline. |
| Thực tế vs dự báo | MỘT PHẦN | Forecast công việc `Gantt.cs:186-226`; tiến độ thực tế WBS từ báo cáo đã xác nhận `Construction.cs:222-245`; 4D Planned% vs Actual% (`BimInsights.cs:21-52`) | Không có dự báo ngày hoàn thành theo WBS ngoài 4D. |
| Mốc (milestone) | MỘT PHẦN | 3 khái niệm: `WbsItem.IsMilestone`, `ProjectTask.IsMilestone` (V085), `prj.Milestone` chỉ tạo từ Contract Intelligence (`ContractIntelligence.cs:377-412`) | Không có màn hình mốc dự án độc lập; `acp.Acceptance.MilestoneId` không được dùng. |
| Phân bổ nguồn lực | MỘT PHẦN | Người phụ trách WBS (`ResponsibleUserId`), người thực hiện + giờ ước tính công việc, workload (`WorkPlan.cs:291`) | Không phân bổ nhân công/vật tư/máy theo WBS-thời gian; không histogram nguồn lực. |
| Change request tiến độ | CHƯA CÓ | – | Xem A. |
| Liên kết tiến độ ↔ chi phí | MỘT PHẦN | `WbsItem.IsCostBearing`, ledger có `WbsItemId` (`Purchasing/Ledger.cs:15-17`), quyết toán chi phí theo WBS | Chi phí thiết bị ghi sổ KHÔNG có WBS/CBS (`Equipment.cs:523`). |
| ↔ khối lượng | MỘT PHẦN | `est.BoqItem.WbsItemId`, BOQ mapping V066, báo cáo tiến độ có `BoqItemId` | % tiến độ và khối lượng nhập độc lập, không suy ra lẫn nhau (`Construction.cs:463-487`). |
| ↔ nhân công | CHƯA CÓ | Timesheet không ghi chi phí (`Work/Timesheets.cs` không tham chiếu Ledger); nhân công vào sổ theo kỳ lương HrOnline (`Finance/Budgets.cs:466`) | Không gắn WBS. |
| ↔ vật tư | MỘT PHẦN | Phiếu kho có `WbsItemId` (`Inventory/Inventory.cs:101`) | – |
| ↔ hợp đồng | MỘT PHẦN | HĐ → dòng HĐ theo BOQ → nghiệm thu | `ops.ProgressEntry.ContractId` có cột nhưng không dùng. |
| Tiến độ cuộn lên theo trọng số | CÓ ĐỦ (có lỗi) | `Construction.cs:222-252` | Xem BUG-03. |

---

## C. Hiện trường

| Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|
| Biện pháp/kế hoạch thi công | CHƯA CÓ | – | Chỉ có tài liệu chung. |
| Nhật ký công trường | CÓ ĐỦ (cơ bản) | `Construction.cs:508-625`; 1 nhật ký/ngày/dự án (unique `V003:1242`), 4-eyes xác nhận (`:578`) | Thiết bị chỉ là text (`EquipmentSummary`), không gắn `eqp.UsageLog`; UI nhật ký không có ảnh (API ảnh dự án có `SiteDiaryId`: `IntelligenceControllers.cs:42`). |
| Lệnh công việc / giao việc | MỘT PHẦN | Công việc (`Work/WorkTasks.cs`), mẫu, checklist, phê duyệt hoàn thành | Không có "phiếu giao việc" cho tổ đội/thầu phụ kèm khối lượng giao. |
| Tổ đội / nhân công | MỘT PHẦN | `ops.SiteDiaryManpower` (đối tác, nghề, số người) `Construction.cs:600-610` | Không có danh mục tổ đội, chấm công công nhân, đơn giá nhân công khoán. |
| Thiết bị | MỘT PHẦN | Điều động, nhật ký sử dụng, chi phí (`Equipment.cs:390-525`) | Giờ máy không sinh chi phí; chi phí không có WBS. |
| Vật tư tại công trường | MỘT PHẦN | Kho dự án, kiểm tra vật liệu đầu vào gắn phiếu nhập (`Construction.cs:640-649, 671`) | – |
| Ghi nhận khối lượng | MỘT PHẦN | `ProgressEntry.Quantity` + `BoqItemId`, chặn vượt BOQ (`Construction.cs:478-486`) | Không kiểm tra BOQ item thuộc đúng WBS (BUG-05). |
| Báo cáo tiến độ | CÓ ĐỦ (cơ bản) | Nháp→Gửi→Xác nhận/Từ chối, chống lùi tiến độ (`Construction.cs:356-478`); báo cáo cho CĐT qua cổng (`ClientPortalAdminService.cs:304`) | Không có báo cáo tuần/tháng tự động theo mẫu. |
| Nghiệm thu nội bộ vs TVGS vs CĐT | MỘT PHẦN | `IsInternal` (không HĐ) vs INVESTOR/SUBCONTRACTOR (`Acceptance.cs:288-372`); duyệt bằng workflow nội bộ | Không có vai trò/chữ ký TVGS; duyệt `ACCEPTANCE` trên cổng CĐT (`cpt.Approval`, `V017:265-280`) KHÔNG liên kết `acp.Acceptance`; `acp.Acceptance.InspectionId` không dùng. |
| QA/QC | MỘT PHẦN | Phiếu kiểm tra 4 loại (`Construction.cs:72-80, 631-675`) | Không có ITP / hold point bắt buộc; FAIL không tự sinh NCR. |
| NCR & khắc phục | MỘT PHẦN | `Construction.cs:683-718` | Không có trường biện pháp khắc phục/nguyên nhân trong `ops.NonConformance`; OPEN→CLOSED trực tiếp bởi bất kỳ người có `ops.quality.manage`, không xác minh 4-eyes; `Note` chỉ vào audit. |
| An toàn (HSE) | MỘT PHẦN | Hồ sơ an toàn + sự cố (`Construction.cs:727-812`) | Không có giấy phép làm việc có duyệt (PERMIT chỉ là bản ghi đóng ngay `:742`). |
| Môi trường | CHƯA CÓ (chỉ loại sự cố `ENVIRONMENT`) | `Construction.cs:78` | – |
| Vấn đề hiện trường (field issue) | CÓ ĐỦ | `FieldIssues.cs` – 4-eyes, ảnh BEFORE/AFTER, offline | – |
| Hoàn công | CHƯA CÓ | – | – |

**Di động:**

| Hạng mục | Trạng thái | Bằng chứng |
|---|---|---|
| Chụp ảnh camera | CÓ ĐỦ (field issue) | `web/src/modules/intelligence/FieldTab.tsx:100,163` (`capture="environment"`) |
| GPS có đồng ý | CÓ ĐỦ | Opt-in `geo` + `navigator.geolocation` `FieldTab.tsx:41-45,51`; server kiểm tra tọa độ `FieldIssues.cs:357` |
| Offline | MỘT PHẦN | Chỉ field issue qua IndexedDB + clientRequestId (`offlineQueue.ts`); nhật ký/tiến độ không offline |
| Ảnh gắn công việc | MỘT PHẦN | Đính kèm công việc (`WorkTasks.cs:23-24`), ảnh dự án gắn WBS/nhật ký (API) |
| Cập nhật tiến độ / khối lượng trên điện thoại | MỘT PHẦN | Giao diện responsive (`layouts/BottomNav.tsx`, `MobileMenu.tsx`), không màn hình di động chuyên dụng |
| Lập biên bản | CHƯA CÓ (trên mobile) | – |
| Duyệt trên điện thoại | MỘT PHẦN | Trang duyệt responsive + Web Push (`public/sw.js`, `modules/push/push.ts:26`) |
| PWA cài đặt được | CHƯA CÓ | Không có `manifest` trong `web/index.html`; SW chỉ push, không cache (`sw.js:1`) |

---

## D. Luồng liên thông Hiện trường → Tiến độ → BOQ → Ngân sách → Hợp đồng → Thanh toán

Luồng thực tế trong mã:

1. **Khối lượng hiện trường**: `ops.ProgressEntry` (Quantity, BoqItemId, %), xác nhận 4-eyes → cập nhật `%` WBS và dự án (`Construction.cs:400-430`). **Dừng tại đây**: ngoài `Construction`, chỉ BIM/CostIntelligence/WorkLinks đọc ProgressEntry để hiển thị (grep `ProgressEntry` ngoài Construction: `BimRepository.cs:527`, `CostIntelligenceRepository.cs:52`, `WorkLinkRepository.cs:26`). **Không có mã nào dùng khối lượng đã xác nhận để lập nghiệm thu.**
2. **Nghiệm thu** (`acp.Acceptance`): người dùng nhập lại khối lượng thủ công; kiểm tra ≤ KL hợp đồng + phát sinh (`Acceptance.cs:331-338`) hoặc ≤ BOQ (nội bộ `:353-356`). Không đối chiếu với KL hiện trường đã xác nhận, không kiểm tra NCR mở / kiểm tra chất lượng đạt.
3. **Duyệt nghiệm thu** → cộng `AcceptedQuantity` dòng HĐ + ghi sổ INCURRED (doanh thu/chi phí) với `WbsItemId` của **đầu phiếu** (một WBS cho cả phiếu), `CostCodeId = null` (`Acceptance.cs:405-436`).
4. **Hồ sơ thanh toán** (`Claims.cs:278-300`): chỉ gom nghiệm thu đã duyệt, chống trùng → CĐT xác nhận → công nợ.
5. **Quyết toán HĐ** (`Claims.cs:434-470`) → thanh lý.

Kết luận D: **MỘT PHẦN** – chuỗi Nghiệm thu → Thanh toán → Sổ chi phí liên thông tốt, nhưng mắt xích **Hiện trường → Nghiệm thu bị đứt** (nhập hai lần, có thể nghiệm thu vượt khối lượng thực hiện đã xác nhận). Phân bổ CBS phụ thuộc bước phân bổ sau (`CostAllocation`), không tự suy từ BOQ.

---

## Lỗi nghi ngờ (đã đối chiếu mã)

| ID | Mức | Mô tả & kịch bản | Bằng chứng |
|---|---|---|---|
| BUG-01 | **High** | Dự án đã HỦY có thể bị kích hoạt lại. Kịch bản: trình kích hoạt (dự án vẫn PLANNING) → người có `Project.Approve` chuyển PLANNING→CANCELLED (được phép, không kiểm tra workflow đang chờ) → người duyệt phê duyệt workflow → `OnApprovedAsync` đặt ACTIVE vô điều kiện, không kiểm tra trạng thái hiện tại. | `Projects.cs:192-207` (không check pending), `Projects.cs:286-290` (SetStatus ACTIVE không điều kiện), `ProjectRepository.cs:118-120` |
| BUG-02 | **High** (nghiệp vụ) | Không thể lập nghiệm thu khi dự án COMPLETED hoặc ON_HOLD: `ValidateAsync` yêu cầu đúng ACTIVE. Thực tế nghiệm thu hoàn thành/thầu phụ cuối thường sau khi chuyển "Hoàn thành"; quyết toán HĐ lại đòi không còn nghiệm thu mở → tắc quy trình, buộc giữ dự án ACTIVE. | `Acceptance.cs:296-297`, `Claims.cs:456-457` |
| BUG-03 | Medium | Hạng mục WBS đã "ngừng sử dụng" (INACTIVE) vẫn tính trọng số trong tiến độ: `Compute` không lọc `Status`. Kịch bản: ngừng một nhánh có trọng số > 0, chưa làm → tiến độ dự án không bao giờ đạt 100%. | `Construction.cs:222-245`, `ConstructionRepository.cs:51-56` (không lọc), `WbsBuilder.cs:238-251` |
| BUG-04 | Medium | Đóng dự án (COMPLETED→CLOSED) và hoàn thành không có điều kiện: còn nghiệm thu/HS thanh toán chờ duyệt, NCR, sự cố, quyết toán chưa duyệt vẫn đóng được; sau khi đóng không xử lý tiếp được (mọi thao tác đòi PLANNING/ACTIVE). | `Constants.cs:28-34`, `Projects.cs:192-207` |
| BUG-05 | Medium | Báo cáo tiến độ cho phép gắn BOQ item của WBS khác: chỉ kiểm tra BOQ item thuộc BOQ đã duyệt của dự án, không so `BoqItem.WbsItemId` với `WbsItemId` của báo cáo → khối lượng ghi sai hạng mục. | `Construction.cs:478-485`, `ConstructionRepository.cs:166-175` |
| BUG-06 | Medium | Nghiệm thu không bị chặn bởi khối lượng hiện trường đã xác nhận → có thể nghiệm thu/thanh toán vượt khối lượng thực hiện. | `Acceptance.cs:284-372` (không tham chiếu ProgressEntry) |
| BUG-07 | Low | `WbsEntryCountAsync` đếm cả báo cáo đã xóa mềm/bị từ chối → hạng mục chỉ có một bản nháp đã xóa thì không thể xóa (`WBS_HAS_PROGRESS`) và không thêm hạng mục con được. | `ConstructionRepository.cs:73-74`, `Construction.cs:300, 335` |
| BUG-08 | Low | Xác nhận tiến độ không kiểm tra dự án còn mở → tiến độ dự án COMPLETED/CLOSED/ON_HOLD vẫn bị thay đổi nếu báo cáo đã gửi trước đó. | `Construction.cs:400-404` (ProgressAccessAsync không requireOpen) |
| BUG-09 | Low – cần xác minh | Kiểm tra vật liệu kết quả CONDITIONAL đặt QC phiếu nhập = PASSED. Có thể là chủ đích, cần xác nhận nghiệp vụ. | `Construction.cs:671` |
| BUG-10 | Low | Báo cáo tiến độ 0% vẫn đặt `ActualStart` của WBS. | `Construction.cs:419` |

---

## Hạ tầng/dữ liệu không dùng (rủi ro trùng lặp)
- `prj.Phase`, `prj.WbsItem.PhaseId`, `acp.Acceptance.MilestoneId/InspectionId`, `ops.ProgressEntry.ContractId`: có cột/bảng, không có mã dùng.
- Hai hệ phụ thuộc/CPM (`prj.TaskDependency` vs `prj.WbsDependency`).

## Kiểm thử hiện có (chưa chạy)
`tests/Conbase.Tests/Integration/OperationsTests.cs`, `GanttTests.cs`, `WbsBuilderTests.cs`, `WorkLinkTests.cs`, `Unit/GanttEngineTests.cs`, `Unit/WbsCodePatternTests.cs`, các test nghiệm thu (`LumpSumAcceptanceTests.cs`, `AcceptanceAmountRoundingTests.cs`). Chưa thấy test cho BUG-01…BUG-08 (chưa xác minh bằng chạy test).
