# Quy trình: Thi công / Chất lượng

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Nhật ký, tiến độ có xác nhận, kiểm tra chất lượng và NCR.

```mermaid
flowchart LR
  ops_crew["Tổ đội / chấm công hiện trường<br/><i>chưa hỗ trợ</i>"]
  ops_diary["Nhật ký công trường"]
  ops_progress["Báo cáo tiến độ"]
  ops_inspection["Kiểm tra chất lượng"]
  ops_ncr["NCR (sự không phù hợp)"]
  ops_crew --> ops_diary
  ops_diary --> ops_progress
  ops_inspection -->|"không đạt"| ops_ncr
  classDef unsupported stroke-dasharray: 5 5,fill:#f4f4f5,color:#71717a
  class ops_crew unsupported
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Tổ đội / chấm công hiện trường *(chưa hỗ trợ)* | `ops.crew` | – | – | – |
| Nhật ký công trường | `ops.diary` | – | `DRAFT`, `SUBMITTED`, `CONFIRMED` | `DUPLICATE_DIARY`, `PROJECT_NOT_OPEN` |
| Báo cáo tiến độ | `ops.progress` | – | `DRAFT`, `SUBMITTED`, `VERIFIED`, `REJECTED` | `FOUR_EYES`, `PROGRESS_REGRESSION`, `PROGRESS_OUT_OF_ORDER` |
| Kiểm tra chất lượng | `ops.inspection` | – | `DRAFT`, `DONE` | `PROJECT_NOT_OPEN`, `ACCEPTANCE_QUALITY_OPEN_ISSUES` |
| NCR (sự không phù hợp) | `ops.ncr` | – | `OPEN`, `IN_PROGRESS`, `CLOSED` | `ACCEPTANCE_QUALITY_OPEN_ISSUES`, `PROJECT_HAS_OPEN_ITEMS` |
