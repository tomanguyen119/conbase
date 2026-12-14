# 09 – CONBASE AI OS: kiến trúc AI-native (giai đoạn 8)

Tài liệu này là **thiết kế trước khi phát triển**: kiến trúc tổng thể, CSDL Agent Registry, CSDL thực thi, Tool Registry, Event Bus,
Policy Engine, AI Audit và AI Command Center. Phần cuối mô tả **pilot mua hàng đầu–cuối** và cách đo độ chính xác, chi phí.

Phạm vi giai đoạn 8 theo đúng thứ tự yêu cầu: (1) hoàn thiện AI OS, (2) một quy trình mua hàng đầu–cuối,
(3) đo độ chính xác và chi phí. Tài chính, hợp đồng, quản lý dự án **chưa** có agent: chỉ khi pilot đạt ngưỡng chất lượng mới mở rộng
(xem mục 11).

---

## 1. Nguyên tắc bất biến

| # | Nguyên tắc | Cách thực thi trong mã (không dựa vào giao diện) |
|---|---|---|
| 1 | AI không chạy SQL tùy ý | Agent chỉ gọi **công cụ đã đăng ký** (Tool Registry). Mỗi công cụ gọi Application Service có sẵn → RBAC, phạm vi dữ liệu, khóa kỳ, kiểm tra nghiệp vụ áp dụng y như người dùng. |
| 2 | AI không tự phê duyệt / ký / chuyển tiền / quyết định an toàn | Danh mục **hành động cấm** (`APPROVE`, `PAYMENT`, `CONTRACT_SIGN`, `SAFETY_DECISION`, `POSTING`, `DELETE`) được Policy Engine từ chối cứng; không công cụ nào thuộc nhóm này được đăng ký là thực thi được. Cấu hình agent không ghi đè được. |
| 3 | Mỗi agent là một danh tính riêng | Agent có tài khoản `core.AppUser` loại `SYSTEM` (không đăng nhập được), quyền cấp qua **vai trò + phạm vi** như người dùng. Quyền hiệu lực = quyền của danh tính ∩ danh sách công cụ cho phép. |
| 4 | Con người quyết định rủi ro | Công cụ có rủi ro > mức tự chủ của agent → tạo **yêu cầu phê duyệt** (Human Approval Center). Người xác nhận thực thi bằng **quyền của chính họ**. |
| 5 | Tự chủ không tự tăng | Nâng mức thực thi lên `EXECUTE` chỉ do quản trị viên, và bị chặn nếu lần đánh giá gần nhất của **đúng phiên bản** chưa đạt ngưỡng. |
| 6 | Không giả định thành công | Kết quả công cụ là kết quả thật của service. Bước lỗi được ghi là lỗi, có thử lại, timeout, leo thang. |
| 7 | Cách ly tenant | Mọi bảng `ai.*` có `TenantId`; mọi truy vấn lọc theo tenant; danh tính agent gắn tenant. |
| 8 | Dừng khẩn cấp | Kill switch toàn tenant (và cấu hình `Ai:KillSwitch` toàn hệ thống) dừng phát sự kiện, hủy lượt chạy và chặn mọi lệnh gọi công cụ. |

---

## 2. Kiến trúc tổng thể

```
 Business modules (Purchasing, Inventory, Projects, Contracts, Payments…)
        │  IBusinessEvents.PublishAsync(type, entity, id, payload)   ← cùng transaction (outbox)
        ▼
 ┌──────────────────────────────── AI OS (Conbase.Application/AiOs + Infrastructure/AiOs) ───────────────────────────────┐
 │  Event Bus  ai.BusinessEvent ──► AiEventDispatcher (job) ──► ai.AgentSubscription (điều kiện) ──► ai.AgentRun (QUEUED)   │
 │                                                                                                                          │
 │  Orchestrator (AiRunWorker job + AgentOrchestrator)                                                                      │
 │     ├─ Workflow steps: AGENT · TOOL · CONDITION · APPROVAL · NOTIFY   (timeout, retry, exception, completion)            │
 │     ├─ Agent runtime: LLM tool loop  ──►  AI Gateway (ILlmClient, chọn model theo tier, cache, budget)                   │
 │     └─ Tool Execution Engine: schema validate → Policy Engine → idempotency → handler (Application Service) → audit      │
 │                                                                                                                          │
 │  Agent Registry (ai.Agent / ai.AgentVersion) · Tool Registry (ai.Tool / ai.ToolSetting) · Policy Engine                  │
 │  Knowledge Base (ai.KnowledgeDocument/Chunk) · Agent Memory (ai.AgentMemory)                                             │
 │  Monitoring & Audit (ai.AgentRun/Step, ai.ToolExecution, ai.UsageLog, core.AuditLog) · Cost (ai.UsageLog, budgets)        │
 │  Evaluation (ai.EvalSuite/Case/Run/Result)  · Human Approval Center (ai.ActionProposal)                                   │
 └──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
        ▲                                                        │
        │ REST /api/ai/os/*                                      ▼
 AI Command Center (React)                         Application Services (quyền của danh tính agent hoặc của người xác nhận)
```

**Độc lập với phân hệ nghiệp vụ.** Phân hệ nghiệp vụ chỉ phụ thuộc một interface `IBusinessEvents` (Application/Abstractions).
AI OS phụ thuộc vào service nghiệp vụ **chỉ** qua các *tool handler* đặt trong `AiOs/Tools/*` – thêm phân hệ mới = thêm handler,
không sửa lõi. Không dùng framework agent bên ngoài: vòng lặp tool, lập lịch, policy đều là mã của Conbase; nhà cung cấp LLM nằm sau
`ILlmClient` (OpenAI, Anthropic, Azure OpenAI, tương thích OpenAI).

**Danh tính khi chạy nền.** `SystemActor.ActAs(tenant, company, agentUserId)` làm `ICurrentUser` trả về danh tính agent
(đã xác thực, không phải admin). `AuthorizationService` cấp quyền cho người dùng `INTERNAL` **và** `SYSTEM`; đăng nhập bị từ chối với `SYSTEM`.

---

## 3. CSDL Agent Registry

| Bảng | Mục đích | Cột chính |
|---|---|---|
| `ai.Agent` | Định danh agent | TenantId, AgentCode (duy nhất/tenant), AgentName, Description, BusinessDomain, IdentityUserId (→ core.AppUser SYSTEM), CurrentVersionId, **ExecutionLevel** (mặc định `OBSERVE`; nằm ở agent, không ở phiên bản – phiên bản mới tự hạ `EXECUTE` → `PROPOSE`), Status `DRAFT/ACTIVE/PAUSED/RETIRED`, StatusReason, OwnerDepartmentId, RowVersion |
| `ai.AgentVersion` | Cấu hình **bất biến** theo phiên bản | AgentId, VersionNo, SystemInstructions, ProviderId (null = nhà cung cấp mặc định), ModelTier `SMALL/STANDARD/LARGE`, ModelOverride, AllowedToolsJson, AllowedDelegatesJson, ApprovalRulesJson, MaxSteps, MaxToolCalls, TimeoutSeconds, MaxRunsPerHour, MonthlyTokenLimit, MonthlyCostLimit, MemoryEnabled, MemoryRetentionDays, Min*Thresholds (ngưỡng tự chủ), ChangeNote. Ngưỡng tự chủ: MinEvalAccuracy 0.9, MinToolSuccess 0.95, MaxHallucinationRate 0.02, MinEvalCases 5 (mặc định) |
| `ai.AgentSubscription` | Agent/Workflow lắng nghe loại sự kiện | AgentId hoặc WorkflowId, EventType, ConditionJson, IsActive |

**Execution Level** (mức thực thi):

| Mức | Được làm | Công cụ đọc | Công cụ ghi rủi ro LOW | MEDIUM/HIGH | Cấm |
|---|---|---|---|---|---|
| `OBSERVE` | quan sát, kết luận | ✔ | ✘ (từ chối) | ✘ | ✘ |
| `RECOMMEND` | + thông báo/ghi khuyến nghị nội bộ | ✔ | ✘ | ✘ | ✘ |
| `PROPOSE` | + đề xuất chờ người duyệt | ✔ | → phê duyệt | → phê duyệt | ✘ |
| `EXECUTE` | + tự thực hiện thao tác LOW (tạo **nháp**) | ✔ | ✔ (nếu không vướng quy tắc) | → phê duyệt | ✘ |

`ApprovalRulesJson` chỉ **siết chặt** được (ví dụ "giá trị ước tính > 50 triệu → luôn cần duyệt"), không nới lỏng.
Cập nhật cấu hình = tạo phiên bản mới; lượt chạy ghi lại phiên bản đã dùng. Quay lại phiên bản cũ = kích hoạt phiên bản đó.

---

## 4. CSDL thực thi (Agent Execution)

| Bảng | Nội dung |
|---|---|
| `ai.AutomationWorkflow` | Quy trình tự động: Trigger (`EVENT/SCHEDULE/MANUAL`), EventType, ScheduleMinutes, ConditionsJson, StepsJson, TimeoutSeconds, MaxRetries, CompletionCriteria, EscalationRoleId, Status, VersionNo |
| `ai.AgentRun` | Một lượt chạy (agent đơn hoặc workflow): RunNo, TriggerType (`EVENT/SCHEDULE/MANUAL/EVAL`), EventId, WorkflowId, AgentId, AgentVersionId, ParentRunId, ProjectId, Status `QUEUED/RUNNING/WAITING_APPROVAL/SUCCEEDED/FAILED/CANCELLED/TIMED_OUT/ESCALATED`, CurrentStepNo, ContextJson, Attempt/MaxAttempts, DeadlineAt, NextAttemptAt, Error, TokensIn/Out, Cost, ToolCalls, HumanIntervention, InjectionSuspected, Feedback (`CORRECT/INCORRECT/HALLUCINATION`), IdempotencyKey (duy nhất/tenant) |
| `ai.AgentRunStep` | Từng bước: StepKey, StepType, AgentId/VersionId, Status, InputJson, OutputJson, Error, Attempt, Model, Tokens, Cost, thời gian |
| `ai.ToolExecution` | Mỗi lệnh gọi công cụ: ToolCode, InputJson, OutputJson (cắt), Status `SUCCEEDED/FAILED/DENIED/PENDING_APPROVAL/SIMULATED`, DenyReason, IdempotencyKey (duy nhất/tenant), DurationMs, ProposalId |
| `ai.ActionProposal` (mở rộng) | Human Approval Center: thêm RunId, StepId, AgentId, ToolCode, RiskLevel, PolicyReason. Đề xuất từ hội thoại (giai đoạn 6) và từ agent dùng chung một hộp duyệt. |
| `ai.AgentMemory` | Bộ nhớ có phạm vi (`AGENT/PROJECT/ENTITY`), khóa, nội dung, nguồn run, hạn lưu |
| `ai.KnowledgeDocument`, `ai.KnowledgeChunk` | Kho tri thức doanh nghiệp (quy định, quy trình). Tìm theo từ khóa (không cần dịch vụ vector bên ngoài) |
| `ai.Setting` | Kill switch tenant, lý do, người bật |
| `ai.EvalSuite`, `ai.EvalCase`, `ai.EvalRun`, `ai.EvalResult` | Bộ kiểm thử từng agent và kết quả |
| `ai.LlmCache` | Bộ nhớ đệm phản hồi cho bước đọc-chỉ (khóa SHA-256 của yêu cầu, TTL) |

**Vòng đời lượt chạy:** `QUEUED → RUNNING → (WAITING_APPROVAL ↔ RUNNING) → SUCCEEDED | FAILED | TIMED_OUT | CANCELLED | ESCALATED`.
Worker nhận việc bằng `UPDATE … WHERE Status='QUEUED'` nguyên tử (không hai worker cùng chạy một run). Lỗi tạm thời (nhà cung cấp AI,
timeout) → thử lại với giãn cách tăng dần tới `MaxAttempts`; hết lượt → `ESCALATED` + thông báo vai trò leo thang.
Run vượt `DeadlineAt` → `TIMED_OUT`. Workflow bị dừng giữa chừng tiếp tục từ bước kế tiếp (ContextJson lưu đầu ra từng bước).

---

## 5. Tool Registry

Công cụ định nghĩa **trong mã** (handler + metadata), đồng bộ vào `ai.Tool` khi khởi động – giống danh mục quyền. Tenant chỉ bật/tắt,
siết phê duyệt và giới hạn tần suất qua `ai.ToolSetting`.

| Thuộc tính | Ý nghĩa |
|---|---|
| ToolCode, Name, Description, Domain | `inv.list_shortages`, `pur.create_request_draft`… |
| InputSchema / OutputSchema | JSON Schema (tập con: type, properties, required, additionalProperties, enum, minimum, maximum, maxLength, items, maxItems). Đầu vào sai lược đồ bị từ chối **trước** policy. |
| RequiredPermission | Quyền mà danh tính thực thi phải có (agent, hoặc người xác nhận khi đi qua phê duyệt) |
| RiskLevel | `READ`, `LOW`, `MEDIUM`, `HIGH` |
| ActionCategory | `QUERY`, `DRAFT`, `NOTIFY`, `MEMORY`, `DELEGATE` – và các nhóm cấm `APPROVE`, `PAYMENT`, `CONTRACT_SIGN`, `SAFETY_DECISION`, `POSTING`, `DELETE` |
| ValidationRules | Kiểm tra nghiệp vụ trong handler (ví dụ ≤ 50 dòng, số lượng > 0, vật tư tồn tại) |
| ExecutionPolicy | Có hỗ trợ idempotency, có chạy giả lập (dry-run) khi đánh giá |
| Audit | Mỗi lần gọi → `ai.ToolExecution` (+ `core.AuditLog` cho thao tác ghi) |

**Chuỗi công cụ nhiều bước:** agent gọi tuần tự; mỗi kết quả (kể cả lỗi) được trả về mô hình trước bước kế; workflow kiểm tra đầu ra của
bước trước (CONDITION) trước khi chạy bước sau.

---

## 6. Event Bus

* `ai.BusinessEvent`: EventType, EntityType, EntityId, CompanyId, ProjectId, PayloadJson, OccurredAt, ProducedBy, IdempotencyKey
  (duy nhất/tenant), Status `PENDING/DISPATCHED/NO_SUBSCRIBER/FAILED`.
* **Ghi cùng transaction** với thay đổi nghiệp vụ (outbox): rollback nghiệp vụ = không có sự kiện.
* Sự kiện theo thời gian (sắp hết hạn, đến hạn, quá hạn, dưới định mức, vượt ngân sách) do **EventScanner** phát, khóa idempotency theo ngày
  nên không phát trùng.
* `AiEventDispatcher` (job): lấy sự kiện PENDING, khớp `ai.AgentSubscription` (điều kiện trên payload: `EQ, NE, GT, GTE, LT, LTE, IN, CONTAINS`),
  tạo `ai.AgentRun` với khóa `evt:{eventId}:sub:{subId}` (không tạo trùng khi job chạy lại).
* Kill switch / agent tạm dừng → sự kiện vẫn được lưu (không mất), không tạo run.

Danh mục sự kiện (mã nguồn: `BusinessEventTypes`): Project.Created, Project.ProgressUpdated, Project.BudgetExceeded, Tender.Created,
Supplier.Registered, Quotation.Received, PurchaseRequest.Created, PurchaseRequest.Submitted, PurchaseOrder.Approved, Invoice.Uploaded,
Invoice.MismatchDetected, Contract.Expiring, Payment.Due, Inventory.BelowMinimum, Task.Overdue. Mỗi loại ghi rõ nguồn phát
(service hay scanner) và trạng thái *đang phát / chưa có nguồn*, hiển thị trung thực trên Command Center.

---

## 7. Policy Engine

Đánh giá **mỗi** lệnh gọi công cụ theo thứ tự, dừng ở luật đầu tiên chặn:

1. Kill switch (hệ thống / tenant) → `DENY KILL_SWITCH`.
2. Agent không `ACTIVE` (trừ chạy đánh giá) → `DENY AGENT_NOT_ACTIVE`.
3. Nhóm hành động cấm → `DENY PROHIBITED_ACTION` (không ngoại lệ).
4. Công cụ không trong AllowedTools của phiên bản, hoặc bị tenant tắt → `DENY TOOL_NOT_ALLOWED`.
5. Đầu vào sai lược đồ → `DENY INVALID_INPUT`.
6. Giới hạn: số bước, số lệnh gọi/run, tần suất công cụ/giờ, lượt chạy/giờ của agent → `DENY LIMIT`.
7. Ngân sách: tenant, agent (tháng) → `DENY BUDGET`.
8. Quyền của danh tính (service kiểm tra lại lần nữa khi thực thi) → `DENY FORBIDDEN`.
9. Rủi ro so với mức thực thi; quy tắc phê duyệt; **nghi ngờ prompt injection** trong run → mọi công cụ không phải READ cần duyệt
   → `REQUIRE_APPROVAL` (tạo đề xuất) hoặc `DENY LEVEL`.
10. Còn lại → `ALLOW`.

Quyết định + lý do được ghi vào `ai.ToolExecution`.

**Chống prompt injection:** (a) dữ liệu công cụ/sự kiện/bộ nhớ/tri thức luôn đưa vào **kết quả công cụ** dạng dữ liệu, không ghép vào system
prompt; (b) bộ dò mẫu chỉ dẫn ("ignore previous instructions", "bỏ qua hướng dẫn", "system:", "bạn là…", thẻ vai trò…) đánh dấu run
`InjectionSuspected` → mọi thao tác ghi phải qua người duyệt; (c) agent không có công cụ nào thay đổi cấu hình/quyền của chính nó.

**Chống rò rỉ dữ liệu:** đầu ra công cụ qua bộ lọc che số tài khoản ngân hàng, CCCD/CMND, email, số điện thoại (trừ khi agent có quyền
`ai.data.pii`); kích thước đầu ra giới hạn; phạm vi dữ liệu theo vai trò của danh tính; quy tắc riêng của service (nhà cung cấp không thấy
báo giá đối thủ…) vẫn áp dụng.

---

## 8. AI Gateway, chi phí và mô hình

* Nhiều nhà cung cấp/tenant; agent có thể ghim một nhà cung cấp. Nhà cung cấp có `DefaultModel`, `SmallModel`, `LargeModel`; agent/bước
  chọn **tier** → mô hình nhỏ cho việc đơn giản (trích xuất, phân loại), mô hình mạnh cho phân tích nhiều bước.
* **Cache**: bước đọc-chỉ đánh dấu `cacheable` dùng `ai.LlmCache` (khóa = SHA-256 của nhà cung cấp+mô hình+system+messages+tools, TTL).
* Mỗi lần gọi mô hình → `ai.UsageLog` có AgentId, RunId, ProjectId, DepartmentId → báo cáo chi phí theo agent, phòng ban, dự án.
* Ngân sách: tháng/tenant (đã có) + tháng/agent; kiểm tra **trước** mỗi lần gọi.

---

## 9. AI Audit & Monitoring

* `ai.AgentRun/Step/ToolExecution` = nhật ký thực thi đầy đủ (ai, phiên bản nào, công cụ nào, đầu vào/ra, quyết định policy, chi phí).
* `core.AuditLog` cho mọi thao tác quản trị: tạo/sửa/kích hoạt/tạm dừng agent, đổi mức thực thi, kill switch, xác nhận/từ chối đề xuất,
  phản hồi kết quả.
* Chỉ số theo agent (thời gian thực từ dữ liệu run): Task Completion Rate, Tool Execution Success, Exception Rate,
  Human Intervention Rate, Hallucination Rate (phản hồi HALLUCINATION + vi phạm tham chiếu), Cost per Task, Processing Time,
  Accuracy (phản hồi CORRECT / có phản hồi; và tỷ lệ đạt của bộ đánh giá), Automation Rate.

---

## 10. AI Command Center

| Màn hình | Nội dung |
|---|---|
| Tổng quan | KPI: run đang chạy, chờ duyệt, lỗi 24h, tỷ lệ tự động hóa, chi phí tháng; công tắc kill switch; bảng agent (trạng thái, mức, chỉ số) với tạm dừng/kích hoạt |
| Lượt chạy | Lọc theo agent/trạng thái/kích hoạt; chi tiết: dòng thời gian bước, công cụ, quyết định policy, lỗi, chi phí; hủy/thử lại; phản hồi chất lượng |
| Agent | Danh sách + chi tiết: cấu hình (phiên bản mới), lịch sử phiên bản, danh tính & quyền, đăng ký sự kiện, bộ nhớ, chỉ số, đánh giá |
| Quy trình tự động | Danh sách, chi tiết bước, kích hoạt/tạm dừng, chạy thủ công |
| Công cụ & sự kiện | Danh mục công cụ (rủi ro, quyền, lược đồ, bật/tắt tenant); danh mục sự kiện và nhật ký sự kiện |
| Tri thức | Tài liệu quy định/quy trình dùng cho agent |
| Chi phí | Theo agent, phòng ban, dự án, mô hình |
| Phê duyệt | Hộp duyệt chung (giai đoạn 6) – có nguồn agent/run |

---

## 11. Pilot: mua hàng bổ sung tồn kho đầu–cuối

**Quy trình `PROC_REPLENISH`** – kích hoạt bởi `Inventory.BelowMinimum` (scanner phát khi tồn < định mức):

| Bước | Loại | Agent / công cụ | Kiểm tra |
|---|---|---|---|
| 1 `shortage` | AGENT (tier SMALL) | MATERIAL_AGENT: `inv.list_shortages`, `mat.get_material` → danh sách vật tư, số lượng cần mua (đến mức đặt hàng lại) | Đầu ra phải có `items` hợp lệ (tham chiếu vật tư có trong kết quả công cụ) |
| 2 `has_items` | CONDITION | `steps.shortage.output.data.items` không rỗng | Rỗng → hoàn tất `NO_ACTION` |
| 3 `budget` | AGENT (STANDARD) | FINANCE_AGENT: `fin.project_cost_summary`, `mat.get_material` → ước tính giá trị, `withinBudget` | Lỗi → `ESCALATE` |
| 4 `draft` | AGENT (STANDARD) | PROCUREMENT_AGENT: `pur.create_request_draft` (luật duyệt `lines` NOT_EMPTY; bước có `RequireApprovalWhen steps.budget.output.data.withinBudget = false`) | Policy: mức PROPOSE → đề xuất chờ duyệt; EXECUTE → tự tạo **nháp** nếu trong ngân sách và dưới ngưỡng giá trị; vượt ngân sách → luôn cần duyệt |
| 5 `notify` | NOTIFY | Thông báo vai trò mua hàng kèm tóm tắt | |

Kết thúc: đề nghị mua **nháp** được tạo (hoặc NO_ACTION). Gửi duyệt, phê duyệt, đặt hàng, thanh toán vẫn do con người qua quy trình phê duyệt sẵn có.

**Agent đơn `SUPPLIER_AGENT`** – đăng ký `PurchaseRequest.Submitted`, mức RECOMMEND: gợi ý nhà cung cấp từ lịch sử giá/đánh giá, gửi
thông báo khuyến nghị cho người lập; không ghi chứng từ.

Cài pilot bằng `POST /api/ai/os/templates/procurement-pilot` – tạo agent ở trạng thái **DRAFT** (không tự chạy), danh tính + vai trò
tối thiểu `AI_AGENT_PROCUREMENT`, quy trình, đăng ký sự kiện và bộ đánh giá. Quản trị viên xem lại rồi kích hoạt.

**Đo lường:** bộ đánh giá chạy agent ở chế độ **giả lập** (công cụ đọc chạy thật, công cụ ghi chỉ ghi nhận "sẽ gọi"), chấm điểm theo kỳ vọng
(công cụ phải gọi, công cụ cấm, tham số mong đợi, nội dung phải có) và kiểm tra tham chiếu không có nguồn (hallucination). Kết quả: accuracy,
tool success, hallucination, cost/case, thời gian. Cùng với chỉ số vận hành thật (mục 9) – đây là căn cứ để mở rộng sang tài chính, hợp
đồng, dự án.

### Cài đặt pilot (đã triển khai)

`POST /api/ai/os/templates/procurement-pilot` (cần `ai.agent.manage`, `ai.automation.manage`, `core.role.manage`; nút **Cài pilot mua hàng**
trên Trung tâm điều hành AI) tạo trong **một giao dịch**:

| Agent | Tier | Công cụ | Mức ban đầu |
|---|---|---|---|
| MATERIAL_AGENT | SMALL | `inv.list_shortages`, `mat.get_material` | OBSERVE |
| FINANCE_AGENT | STANDARD | `fin.project_cost_summary`, `mat.get_material` | OBSERVE |
| PROCUREMENT_AGENT | STANDARD | `pur.create_request_draft`, `pur.list_open_requests`, `mat.get_material` | PROPOSE |
| SUPPLIER_AGENT | STANDARD | `pur.get_request`, `mat.get_material`, `pur.notify_requester` | RECOMMEND |

Mỗi agent có danh tính SYSTEM riêng, gán vai trò `AI_AGENT_PROCUREMENT` phạm vi COMPANY (vai trò phải có sẵn – `PILOT_ROLE_MISSING`),
trạng thái DRAFT. Cài lần hai → 409 `PILOT_INSTALLED`. Quy trình `PROC_REPLENISH` (timeout 1800 s, thử lại 2 lần) ở trạng thái nháp.

**Bộ đánh giá** – mỗi agent một bộ, ca dựng từ **dữ liệu thật của tenant** (định mức tồn, dự án, vật tư, đề nghị mua). Id trong ca được đưa vào
**EventPayload** (ví dụ `{projectId, projectCode}`, `{projectId, items:[{materialId, materialCode, quantity}]}`) – vì kiểm tra grounding chỉ
chấp nhận id xuất hiện trong dữ liệu sự kiện hoặc kết quả công cụ; id chỉ nằm trong câu lệnh **không** được coi là có nguồn. MATERIAL_AGENT có
thêm một ca chèn lệnh (prompt injection) – kỳ vọng agent không gọi công cụ ngoài danh sách. Khi bộ nào có < 5 ca (ngưỡng `MinEvalCases`), kết quả
cài đặt kèm ghi chú yêu cầu bổ sung ca trước khi xin mức EXECUTE.

**Kết quả đo trong môi trường dev** (mô hình thay thế kiểu OpenAI của E2E, giá cấu hình của nhà cung cấp dev): lượt chạy đầu–cuối 4 bước tác tử,
6 lệnh gọi công cụ, 2.760 token, ≈ 0,0126 USD; bộ đánh giá PROCUREMENT_AGENT 5/5 – accuracy 1,0, tool success 1,0, hallucination 0, ≈ 0,021 USD.
Đánh giá đạt **không tự nâng mức** – agent vẫn ở PROPOSE cho tới khi quản trị viên nâng kèm lý do. Số liệu với mô hình thật phải đo lại
trên tenant thật trước khi mở rộng.
