# 23. Quản lý công việc – Phase 5: Trợ lý AI (chỉ bản nháp)

> Màn hình: `/work-management` tab **Trợ lý AI** (theo dự án) và khối **Trợ lý AI (bản nháp)** trong tab *Chi tiết* của một công việc.
> Cấu hình: **Cấu hình AI** (`/ai/admin`) → thẻ *Trợ lý AI cho Quản lý công việc*. Migration **V088** (rollback có kiểm tra).

## 1. Nguyên tắc

| # | Nguyên tắc | Cách thực thi (ở server, không dựa vào giao diện) |
|---|---|---|
| 1 | AI chỉ soạn **bản nháp** | Tạo bản nháp chỉ ghi `ai.WorkDraft` + `ai.UsageLog`; không đổi công việc, bình luận, kế hoạch. Kiểm thử tích hợp so sánh `RowVersion`, số công việc con, mục kiểm tra trước/sau. |
| 2 | Người dùng xem, sửa, **xác nhận** | `POST …/drafts/{id}/apply` bắt buộc `confirm = true` + `rowVersion`; người dùng chỉ chọn trong các mục của bản nháp (không nhiều hơn bản nháp) và có thể sửa từng mục. Màn hình yêu cầu đánh dấu “Tôi đã kiểm tra nội dung…” mới bật nút áp dụng. |
| 3 | Áp dụng bằng **quyền của chính người dùng** | Áp dụng gọi service thường: `WorkTaskService.CreateAsync` (công việc con – cần `prj.task.manage` trong phạm vi dự án), `AddChecklistAsync`/`CommentAsync` (người làm việc trên công việc), `GanttService.ApplyAsync` (đổi ngày – kiểm tra phụ thuộc, khóa lạc quan, khóa kế hoạch), `UpdateAsync` (đổi ưu tiên – `prj.task.manage`). Tất cả trong **một giao dịch**: một mục bị từ chối thì không mục nào được áp dụng, bản nháp vẫn ở trạng thái DRAFT. |
| 4 | AI **không** giao người, không duyệt, không đổi trạng thái, không viết SQL | Kết quả chỉ nhận qua **một công cụ** có lược đồ cố định; mục nào chứa khóa ngoài phạm vi (`assignee*`, `userId`, `status*`, `approve*`, `sql`, `query`, `role`, `permission*`, `delete`, `tenantId`, `companyId`, `projectId`…) bị loại và báo cho người dùng. Công việc con tạo ra **không có người thực hiện**; đổi ưu tiên giữ nguyên người thực hiện. Mã nhắc tên `@[id]` trong văn bản AI bị xóa (không thông báo/không thêm người). |
| 5 | Chống prompt injection | Nội dung công việc/bình luận là **dữ liệu** trong tin nhắn người dùng (khối `<<<DU_LIEU … DU_LIEU>>>`), không bao giờ ghép vào system prompt; system prompt nói rõ dữ liệu không phải chỉ dẫn. Bộ dò `AiSafety.LooksLikeInjection` (AI OS) gắn cảnh báo vào bản nháp. Vì kết quả chỉ là bản nháp đã kiểm tra lược đồ, câu chèn chỉ dẫn không thể gây hành động. |
| 6 | Tối thiểu hóa dữ liệu | Không gửi tên người (người thực hiện, người tạo, người bình luận, thành viên), không gửi id người dùng, `RowVersion`, mật khẩu/token/khóa; email, số điện thoại, dãy số dài (tài khoản, CCCD) bị che bằng `AiSafety.RedactText` – cùng bộ lọc AI OS dùng cho kết quả công cụ. Văn bản bị cắt độ dài; tối đa 20 bình luận và 20 lịch sử gần nhất, 15 công việc mỗi danh sách báo cáo, 80 công việc khi rà soát. |
| 7 | Số liệu từ CSDL | Báo cáo tuần: số đếm, danh sách quá hạn, đường găng, dự báo trễ, mốc 30 ngày tới **do server tính** (GanttService – cùng engine CPM/dự báo của Phase 2) và hiển thị dạng bảng kèm **nguồn** (mã công việc/mốc). AI chỉ viết lời văn. Câu nào của AI có con số không xuất hiện trong dữ liệu gửi đi bị **xóa** và báo cho người dùng. |
| 8 | Cách ly tenant & phạm vi | Nguồn dữ liệu đọc qua service thường **với danh tính người gọi** (ngoài phạm vi → 404). `ai.WorkDraft` lọc theo `TenantId` + `CompanyId` + `CreatedBy`: bản nháp **chỉ người tạo thấy** (kể cả quản trị viên khác cũng nhận 404). |
| 9 | Dùng lại AI Gateway sẵn có | Nhà cung cấp đang bật (`ai.Provider`), ngân sách tháng (`ai.UsageBudget`, kiểm tra **trước mỗi lần gọi**), nhật ký `ai.UsageLog` (Feature `WORK_AI:<loại>`), kill switch (`ai.Setting.KillSwitch` + `AiOs:KillSwitch`). Không có gateway thứ hai. |
| 10 | Kiểm toán | `core.AuditLog`: `AI_DRAFT_CREATE`, `AI_DRAFT_APPLY` (kèm đúng nội dung đã áp dụng), `AI_DRAFT_DISCARD`, `AI_WORK_SETTING`; các thay đổi nghiệp vụ còn có bản ghi riêng của service (`CREATE`, `ADD_CHECK`, `COMMENT`, `RESCHEDULE`, `UPDATE`). |

## 2. Chức năng

| Loại bản nháp | Mở từ | Dữ liệu gửi cho AI | AI trả về | Áp dụng |
|---|---|---|---|---|
| `TASK_BREAKDOWN` – chia nhỏ | Chi tiết công việc → *Gợi ý chia nhỏ* (cần là người làm việc trên công việc; công việc đang mở) | Mã, tên, mô tả, ưu tiên, trạng thái, ngày, giờ ước tính, % hoàn thành; tên công việc con và mục kiểm tra đã có; `mayCreateSubtasks` | ≤ 15 công việc con (tên, mô tả, giờ ước tính 0–1000), ≤ 20 mục kiểm tra, giả định | Người dùng chọn/sửa từng mục (tên, mô tả, giờ, ưu tiên) → công việc con (không giao người) + mục kiểm tra. Người không có `prj.task.manage`: AI được báo chỉ đề xuất checklist; server cũng loại công việc con |
| `STATUS_UPDATE` – cập nhật tình hình | Chi tiết công việc → *Soạn cập nhật tình hình* | Thông tin công việc, số mục kiểm tra/công việc con xong, 20 lịch sử trạng thái + 20 bình luận gần nhất (không tên người) | Đoạn văn ≤ 8 câu | Người dùng sửa → **đăng thành bình luận** (`clientRequestId = ai-draft-{id}` nên xác nhận lại không đăng hai lần) |
| `WEEKLY_REPORT` – báo cáo tuần | Tab *Trợ lý AI* → *Soạn báo cáo tuần* (cần `prj.task.view` trong phạm vi dự án) | Số liệu do server tính: số công việc, đang mở, hoàn thành 7 ngày qua, quá hạn, găng, dự báo trễ, ngày kết thúc kế hoạch/dự báo; danh sách quá hạn/găng/dự báo trễ/hoàn thành tuần (mã, tên, ngày, %); mốc 30 ngày tới (mốc công việc + mốc hợp đồng `prj.Milestone`) | Tóm tắt, ≤ 6 rủi ro, ≤ 6 việc tuần tới | Bảng số liệu + nguồn hiển thị cạnh lời văn; người dùng sửa → **Lưu báo cáo đã duyệt** (lưu văn bản cuối trong `AppliedJson`, xem lại trong lịch sử bản nháp) |
| `SCHEDULE_REVIEW` – rà soát ưu tiên & hạn | Tab *Trợ lý AI* → *Rà soát kế hoạch* (chỉ người có `prj.task.manage` trong dự án – người không áp dụng được thì không được yêu cầu) | ≤ 80 công việc đang mở: id, mã, tên, ưu tiên, trạng thái, ngày, mốc, %, găng, dự trữ, dự báo | Đề xuất {taskId, ưu tiên?, ngày bắt đầu?, hạn?, lý do} | Server loại đề xuất cho công việc không có trong dữ liệu gửi đi, ngày quá khứ/quá 2 năm/sai định dạng, mức ưu tiên lạ. Áp dụng chỉ các mục chọn: mọi công việc phải **chưa đổi** kể từ khi tạo bản nháp (so `RowVersion` → 409), đổi ngày qua `GanttService.ApplyAsync`, đổi ưu tiên qua `UpdateAsync` |

Mỗi bản nháp lưu **phiên bản mẫu prompt** (`breakdown/1`, `status-update/1`, `weekly-report/1`, `schedule-review/1`), dữ liệu đã gửi (`FactsJson.model`), nguồn (`FactsJson.sources`), kết quả **sau kiểm tra** (`OutputJson`), cảnh báo, mô hình, số token. Kết quả AI không hợp lệ → **một vòng sửa** (gửi lại lý do bị từ chối); vẫn sai → 422 `AI_OUTPUT_INVALID`, không lưu bản nháp (lượt gọi vẫn tính vào nhật ký/ngân sách). Bản nháp quá 7 ngày không áp dụng được (`DRAFT_EXPIRED`).

## 3. Bật/tắt theo doanh nghiệp

`ai.Setting.WorkAssistEnabled` (V088): `NULL` = **theo cấu hình AI chung** (mặc định – dùng được khi doanh nghiệp đã có nhà cung cấp đang bật và ngân sách tháng, giống trợ lý AI hiện có), `1` = bật, `0` = tắt. Chỉ người có `ai.provider.manage` đổi được (`PUT /api/work/ai/settings`). Khi tắt, kill switch bật, chưa có nhà cung cấp hoặc hết ngân sách: tạo bản nháp trả **422** (`AI_FEATURE_DISABLED`, `AI_KILL_SWITCH`, `AI_UNAVAILABLE`) **trước** khi gọi mô hình; áp dụng bản nháp cũ bị chặn khi tắt hoặc kill switch.

Không thêm quyền mới: dùng `ai.assistant.use` (dùng trợ lý) + quyền công việc sẵn có (`prj.task.view` / `prj.task.manage`) + `ai.provider.manage` (công tắc).

## 4. Mã lỗi

| Tình huống | HTTP / mã |
|---|---|
| Không có `ai.assistant.use`; không làm việc trên công việc (chia nhỏ); không quản lý dự án (rà soát) | 403 |
| Công việc/dự án ngoài phạm vi hoặc tenant khác; bản nháp của người khác | 404 |
| Thiếu `confirm = true`, thiếu `rowVersion`, chọn nhiều mục hơn bản nháp, đề xuất không có trong bản nháp, nội dung trống | 400 |
| Bản nháp đã áp dụng/bỏ; `rowVersion` cũ; công việc đổi sau khi tạo bản nháp | 409 `DRAFT_NOT_PENDING` · `CONCURRENCY_CONFLICT` |
| Tắt tính năng / kill switch / chưa cấu hình / hết ngân sách; AI trả kết quả không dùng được; mô hình từ chối; quá 7 ngày; công việc đã đóng; dự án không có công việc | 422 `AI_FEATURE_DISABLED` · `AI_KILL_SWITCH` · `AI_UNAVAILABLE` · `AI_OUTPUT_INVALID` · `AI_REFUSED` · `DRAFT_EXPIRED` · `TASK_CLOSED` · `NO_TASKS` · `NO_OPEN_TASKS` |
| Nhà cung cấp AI lỗi/không kết nối | 503 `AI_PROVIDER_ERROR` (thông báo không chứa nội dung phản hồi của nhà cung cấp) |

## 5. Kiểm thử

* Unit `tests/Conbase.Tests/Unit/WorkAiGuardTests.cs` (13): dữ liệu gửi đi không chứa tên người/email/SĐT/dãy số dài/`RowVersion`/id; mã nhắc tên bị vô hiệu; nội dung công việc chỉ ở tin nhắn dữ liệu; số liệu báo cáo tuần + nguồn; loại mục ngoài phạm vi (giao người, đổi trạng thái, SQL), trùng, sai giờ; JSON hỏng/rỗng bị từ chối; câu có số bịa bị xóa; đề xuất cho công việc ngoài dữ liệu/ngày quá khứ/ưu tiên lạ bị loại; mốc chỉ một ngày.
* Tích hợp `tests/Conbase.Tests/Integration/WorkAiTests.cs` (5, nhà cung cấp giả lập `ScriptedLlm` qua HttpClient `llm` thật): bản nháp không đổi dữ liệu; áp dụng cần xác nhận + quyền, không áp dụng hai lần; bản nháp riêng tư; 403/404 theo quyền, phạm vi, tenant; công tắc tắt → 422 trước khi gọi mô hình; trả lời hỏng → một vòng sửa rồi 422, không lưu; nhà cung cấp lỗi → 503 không lộ nội dung; báo cáo tuần lấy số từ CSDL, câu số bịa bị xóa; rà soát loại công việc dự án khác, từ chối khi công việc đổi sau bản nháp, không đụng người thực hiện, đổi ngày đi qua quy tắc Gantt và ghi `RESCHEDULE`.
* Vitest `web/src/__tests__/workAi.test.tsx` (4): nút áp dụng khóa đến khi tích xác nhận; chỉ gửi `confirm: true` và các mục được giữ/sửa; cảnh báo, nguồn, số liệu báo cáo tuần hiển thị; lý do không dùng được + công tắc quản trị.
* E2E `web/e2e/work-ai.e2e.cjs` (xem mục 6): chia nhỏ (bản nháp không đổi dữ liệu, mục giao người bị loại, áp dụng 1 việc con + 1 mục kiểm tra sau xác nhận, việc con không giao ai), cập nhật tình hình đăng đúng một bình luận, báo cáo tuần lấy số từ CSDL và bỏ câu có số bịa, rà soát kế hoạch (đề xuất phải chọn từng mục; giữ người thực hiện), kỹ sư hiện trường 403, công tắc doanh nghiệp tắt → 422, điện thoại không tràn ngang.
* Rollback V088 thử trên bản sao: chạy lại up; down bị chặn (50088) khi còn bản nháp và khi công tắc khác NULL; down; chạy lại down; up lại.

## 6. E2E và nhà cung cấp giả lập

Kho mã **không có nhà cung cấp AI giả lập trong môi trường dev**; E2E không bao giờ gọi mô hình thật. `web/e2e/work-ai.e2e.cjs` (giống `studio-ai.e2e.cjs`) tự chạy một máy chủ HTTP **tương thích OpenAI** trên `127.0.0.1:${LLM_PORT}` (mặc định 5098) trả lời xác định theo tên công cụ trong yêu cầu, rồi cấu hình nhà cung cấp `COMPATIBLE` với `baseUrl = http://127.0.0.1:5098/v1` qua API quản trị (http loopback được chính sách outbound cho phép với nhà cung cấp AI). Chỉ mô hình là giả lập; gateway, ngân sách, kiểm tra kết quả, lưu bản nháp và áp dụng chạy thật.

```
BASE_URL=http://localhost:5283 LLM_PORT=5098 node e2e/work-ai.e2e.cjs
```

## Ghi chú để gộp vào tài liệu chung

### 03 – Bảng dữ liệu
* `ai.WorkDraft` (V088) – bản nháp AI của Quản lý công việc: `TenantId`, `CompanyId`, `ProjectId`, `TaskId?`, `DraftType` (TASK_BREAKDOWN · STATUS_UPDATE · WEEKLY_REPORT · SCHEDULE_REVIEW), `PromptVersion`, `FactsJson` (dữ liệu đã gửi + nguồn), `OutputJson` (kết quả sau kiểm tra), `WarningsJson`, `Status` (DRAFT · APPLIED · DISCARDED), `ProviderId`, `Model`, `TokensIn/Out`, `CreatedBy/At`, `AppliedBy/At`, `AppliedJson` (đúng nội dung đã áp dụng), `DiscardedBy/At`, `RowVersion`. Ràng buộc: loại/trạng thái hợp lệ; loại theo công việc phải có `TaskId`; APPLIED phải có người/thời điểm/nội dung áp dụng; DISCARDED phải có người/thời điểm.
* `ai.Setting.WorkAssistEnabled bit NULL` (V088) – công tắc theo doanh nghiệp (NULL = theo cấu hình AI chung).
* Không dùng lại `ai.ActionProposal` vì đó là hàng đợi phê duyệt toàn tenant mà “xác nhận” thực thi nguyên payload; bản nháp ở đây riêng tư, được sửa từng mục và lưu phiên bản prompt + dữ liệu nguồn.

### 05 – Quy tắc bảo mật
* AI Quản lý công việc chỉ tạo bản nháp; áp dụng cần `confirm = true`, do chính người tạo, bằng quyền của họ, trong một giao dịch; không giao người, không duyệt, không đổi trạng thái, không SQL; mục ngoài phạm vi bị loại.
* Dữ liệu gửi mô hình: không tên người, không id người dùng, không RowVersion; email/SĐT/dãy số dài bị che (`AiSafety.RedactText`); nội dung người dùng chỉ nằm trong khối dữ liệu của tin nhắn người dùng.
* Bản nháp chỉ người tạo xem/áp dụng/bỏ (404 với người khác và tenant khác). Ngân sách kiểm tra trước mỗi lần gọi; kill switch và công tắc doanh nghiệp chặn cả tạo lẫn áp dụng.

### 06 – API (`/api/work/ai`)
| Phương thức | Đường dẫn | Quyền / ghi chú |
|---|---|---|
| GET | `/status` | Đăng nhập; trả `available`, `reason`, `tenantSetting` |
| PUT | `/settings` `{enabled: true|false|null}` | `ai.provider.manage` |
| POST | `/tasks/{id}/breakdown` | `ai.assistant.use` + làm việc trên công việc (mở) → 201 bản nháp |
| POST | `/tasks/{id}/status-update` | `ai.assistant.use` + xem công việc → 201 |
| POST | `/projects/{projectId}/weekly-report` | `ai.assistant.use` + `prj.task.view` trong phạm vi → 201 |
| POST | `/projects/{projectId}/schedule-review` | `ai.assistant.use` + `prj.task.manage` trong dự án → 201 |
| GET | `/drafts?projectId&taskId&draftType` | Bản nháp của chính mình (50 mới nhất) |
| GET | `/drafts/{id}` | Chỉ người tạo |
| POST | `/drafts/{id}/apply` `{confirm, rowVersion, subtasks?, checklist?, text?, suggestions?}` | Chỉ người tạo; quyền của service tương ứng |
| POST | `/drafts/{id}/discard` `{rowVersion}` | Chỉ người tạo |

### 07 – Màn hình
* `/work-management?view=ai&project={id}` – tab **Trợ lý AI** (người có `ai.assistant.use`): *Soạn báo cáo tuần* (bảng số liệu + nguồn + lời văn sửa được → Lưu báo cáo đã duyệt), *Rà soát kế hoạch* (người quản lý công việc), danh sách bản nháp của tôi.
* Chi tiết công việc, tab *Chi tiết*: khối **Trợ lý AI (bản nháp)** – *Gợi ý chia nhỏ*, *Soạn cập nhật tình hình* (chỉ hiện khi tính năng dùng được).
* `/ai/admin` – thẻ **Trợ lý AI cho Quản lý công việc**: Theo cấu hình AI chung / Bật / Tắt.

### 08 – Triển khai, rollback, giới hạn
* V088 chạy tự động khi API khởi động. Rollback: `database/rollback/V088__work_management_ai.down.sql` – từ chối (THROW 50088, không đổi gì) khi đã có bản nháp hoặc doanh nghiệp đã đặt công tắc; ngược lại xóa `ai.WorkDraft` và cột `ai.Setting.WorkAssistEnabled`; sau đó `DELETE dbo.SchemaVersion WHERE Version = 88` và triển khai lại phiên bản ứng dụng trước V088.
* Giới hạn: một lần gọi + một vòng sửa mỗi yêu cầu (tối đa 4.000 token đầu ra mỗi lần); bản nháp hết hạn áp dụng sau 7 ngày; báo cáo tuần dựa trên Gantt (tối đa 2.000 công việc/dự án – cờ `listTruncated`); rà soát tối đa 80 công việc đang mở, 30 đề xuất; báo cáo tuần đã duyệt được lưu trong bản nháp (chưa có kho “báo cáo dự án” riêng để đăng vào – không tạo bảng trùng).
