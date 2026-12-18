# 27 – Kiểm kê chức năng xuất / tải tệp và Export Security Pipeline

Phạm vi: đặc tả PHẦN N §39, §41, §44 (mục 11–13), §45 – "Audit tất cả module có chức năng Export … không cho phép từng module tự tạo file và bỏ qua
Export Security Pipeline". Tài liệu này liệt kê **mọi chỗ Conbase trao một tệp cho người dùng hoặc gửi tệp ra ngoài**, cách mỗi chỗ đi qua
pipeline, và các kiểm tra tự động giữ cho điều đó luôn đúng.

Chính sách xuất, phân loại tài liệu, watermark và nhật ký xuất (bảng `sec.*`, màn hình Cài đặt → Bảo mật) thuộc phần pipeline / watermark
(tài liệu riêng). Phần này chỉ bảo đảm **mọi tệp đều phải đi qua pipeline**, sau khi module đã tự kiểm quyền.

## 1. Nguyên tắc

1. Module kiểm quyền dữ liệu của chính nó trước (quyền chức năng + phạm vi công ty / dự án + tenant lấy từ danh tính đăng nhập). Bản ghi
   ngoài phạm vi hoặc của tenant khác trả **404** (không lộ sự tồn tại) – pipeline không được gọi.
2. Sau đó mới gọi `IExportSecurityPipeline.ExportAsync(request, produce)`: pipeline xét chính sách (Deny / MFA / phê duyệt / số dòng / dung lượng),
   rồi mới chạy `produce` (tạo tệp hoặc đọc tệp lưu trữ), áp watermark theo định dạng và ghi nhật ký xuất.
3. API chỉ trả tệp qua **một helper duy nhất** `ExportResults` (`src/Conbase.Api/Infrastructure/ExportResults.cs`):
   - `this.ExportAsync(request, produce)` – chạy pipeline ngay trong action (tệp tạo ở controller, hoặc tệp lưu trữ đã được service mở sau khi kiểm quyền);
   - `this.SendExport(result)` – gửi `ExportResult` mà service đã lấy từ pipeline (dự toán, Report Studio).
   Action trả kiểu `ExportActionResult` (chỉ helper tạo được). Phản hồi luôn có: tên tệp an toàn (bỏ đường dẫn, ký tự điều khiển / dành riêng, tối đa
   150 ký tự, giữ phần mở rộng, tiếng Việt mã hoá RFC 5987), `Cache-Control: private, no-store`, `Pragma: no-cache`, `X-Content-Type-Options: nosniff`,
   `X-Export-Audit-Id` (id nhật ký xuất, rỗng khi pipeline không ghi), `X-Export-Watermarked` (`true`/`false`), `X-Export-Classification` (nếu có),
   `X-Export-Notes` (ghi chú cho người dùng, mã hoá phần trăm). Các header này được CORS cho phép đọc.
4. Mục đích (`Purpose`): **EXPORT** = tệp do hệ thống lập từ dữ liệu; **DOWNLOAD** = tệp gốc đã lưu (tài liệu, đính kèm, ảnh, IFC). Endpoint nào
   trả nguyên tệp thì là DOWNLOAD, kể cả khi màn hình chỉ dùng để xem (ảnh hiện trường, trình xem IFC) – vì byte đã rời hệ thống; không có
   endpoint "PREVIEW" lỏng hơn để lách chính sách tải xuống. Không có tệp PRINT nào do máy chủ lập (xem §4).
5. Phân loại (`Classification`): module chỉ truyền khi bản ghi **tự mang mức bảo mật** (`doc.Document.Confidentiality`: PUBLIC → PUBLIC,
   INTERNAL → INTERNAL, CONFIDENTIAL → CONFIDENTIAL, RESTRICTED → HIGHLY_CONFIDENTIAL). Còn lại để `null` để quy tắc phân loại của quản trị quyết
   định; cột "Gợi ý phân loại" dưới đây chỉ là gợi ý khi cấu hình quy tắc.

## 2. Bảng kiểm kê (18 endpoint + 1 luồng nền)

Mã module / loại tài liệu nằm trong `src/Conbase.Application/Security/ExportCatalog.cs` (`ExportModules`, `ExportDocumentTypes`, `ExportCatalog.Points`).

| # | Endpoint (GET) | Module · Loại tài liệu | Định dạng | Mục đích | Gợi ý phân loại | Quyền kiểm tra trước pipeline | Số dòng | Pipeline gọi ở |
|---|---|---|---|---|---|---|---|---|
| 1 | `/api/partners/export` | PARTNER · PARTNER_LIST | XLSX | EXPORT | CONFIDENTIAL (MST, liên hệ) | `ExportGuard` (step-up nếu chính sách yêu cầu) + quyền xem đối tác | Có | Controller |
| 2 | `/api/projects/export` | PROJECT · PROJECT_LIST | XLSX | EXPORT | CONFIDENTIAL (giá trị HĐ, ngân sách) | `ExportGuard` + `prj.project.view` + phạm vi dự án | Có | Controller |
| 3 | `/api/documents/{id}/download` | DOCUMENT · DOCUMENT | theo tệp | DOWNLOAD | theo `Confidentiality` của tài liệu | `doc.document.view` + công ty + dự án + quy tắc RESTRICTED | – | Controller |
| 4 | `/api/reports/{id}/export?format=xlsx\|csv` | REPORT · REPORT_DATA | XLSX, CSV | EXPORT | CONFIDENTIAL | `ExportGuard` + quyền xem báo cáo / nguồn dữ liệu + phạm vi | Có | Controller |
| 5 | `/api/studio/exports/{id}/download` | REPORT_STUDIO · STUDIO_REPORT / STUDIO_SCHEDULED_REPORT | XLSX, PDF, CSV, XLSX theo mẫu | EXPORT | CONFIDENTIAL | `ExportGuard` + `rpt.report.view`/`manage` + chỉ chủ của tệp | Không lưu | Service (`StudioExportService.DownloadAsync`) |
| 6 | `/api/bim/models/{id}/versions/{versionId}/file` | BIM · IFC_MODEL | IFC | DOWNLOAD | CONFIDENTIAL | `bim.model.view` + công ty + dự án + phiên bản READY | – | Controller |
| 7 | `/api/client-portal/projects/{pid}/files/{pubId}` (người dùng ngoài – chủ đầu tư) | CLIENT_PORTAL · PUBLISHED_FILE | theo tệp (tài liệu, ảnh, IFC đã công bố) | DOWNLOAD | INTERNAL (đã chủ động công bố) | tài khoản CLIENT + dự án được cấp, còn hạn + bản công bố ACTIVE | – | Controller |
| 8 | `/api/portal/files/{id}/download` (nhà cung cấp / thầu phụ) | SUPPLIER_PORTAL · PORTAL_FILE | theo tệp | DOWNLOAD | CONFIDENTIAL | tài khoản cổng + chỉ tệp của chính đối tác | – | Controller |
| 9 | `/api/site-photos/{id}/file` | CONSTRUCTION · SITE_PHOTO | JPG, PNG, WEBP | DOWNLOAD | INTERNAL | `prj.project.view` + phạm vi dự án của ảnh | – | Controller |
| 10 | `/api/projects/{pid}/wbs/export` | CONSTRUCTION · WBS | XLSX | EXPORT | INTERNAL | `prj.project.view` + phạm vi dự án | Có | Controller |
| 11 | `/api/estimates/{id}/export?format=xlsx\|pdf&report=…` | ESTIMATE · ESTIMATE_REPORT | XLSX, PDF | EXPORT | CONFIDENTIAL | `est.boq.view` + dự toán trong phạm vi + kiểm mã snapshot | – | Service (`EstimateReportService.ExportAsync`) |
| 12 | `/api/boqs/{id}/export.xlsx` | ESTIMATE · BOQ_SHEET | XLSX | EXPORT | CONFIDENTIAL | `est.boq.view` + phạm vi | Có (dòng + dòng đo bóc) | Controller |
| 13 | `/api/est-library/templates/{kind}.xlsx` | ESTIMATE_LIBRARY · IMPORT_TEMPLATE | XLSX (chỉ tiêu đề cột) | DOWNLOAD | PUBLIC | `est.library.view` | 0 | Controller |
| 14 | `/api/budgets/{id}/export` | FINANCE · BUDGET | XLSX | EXPORT | CONFIDENTIAL | `fin.budget.view` + phạm vi dự án | Có | Controller |
| 15 | `/api/work/tasks/{id}/attachments/{documentId}` | WORK · TASK_ATTACHMENT | theo tệp | DOWNLOAD | theo `Confidentiality` của tài liệu | `prj.task.view` + công việc nhìn thấy được + tệp thuộc công việc | – | Controller |
| 16 | `/api/security/watermark/assets/{id}/content` (V090) | SECURITY · WATERMARK_LOGO | PNG, JPG | DOWNLOAD | INTERNAL | `sec.watermark.manage` + cùng tenant | – | Controller |
| 17 | `/api/security/exports/audit/export` (V091) | SECURITY · EXPORT_AUDIT_LOG | XLSX, CSV | EXPORT | CONFIDENTIAL | `sec.export.audit` + cùng tenant | Có | Controller |
| 18 | `/api/files/signed/{token}` (V091) | theo trình xử lý đã đăng ký | theo tệp | DOWNLOAD | theo trình xử lý | mã HMAC còn hạn + quyền người dùng kiểm tra lại khi tải | – | Controller (trình xử lý gọi pipeline) |
| N | Luồng nền Report Studio (`ReportDistributionProcessor`) – xuất theo yêu cầu và gửi theo lịch | REPORT_STUDIO | XLSX, PDF, CSV, XLSX theo mẫu | – | – | chạy **với quyền của chính người nhận** lúc chạy | – | Không trao tệp: xem dưới |

Luồng nền Report Studio: tệp được lập với quyền của người nhận và **chỉ lưu riêng** trong kho lưu trữ (không URL công khai); e-mail **chỉ chứa
liên kết** tới màn hình "Tệp xuất của tôi" (không đính kèm). Tệp chỉ rời hệ thống khi chính người đó tải ở endpoint #5 – lúc đó pipeline chạy
với người tải, chính sách đang hiệu lực, và loại tài liệu `STUDIO_SCHEDULED_REPORT` khi tệp đến từ lịch gửi (id lịch giữ trong `rpt.ExportJob`,
`EntityName = rpt.ExportJob`). Vì vậy pipeline không chạy trong tác vụ nền (không có người dùng để hỏi MFA / phê duyệt; watermark và nhật ký
phải gắn với người thực sự tải). Không có chỗ nào trong Conbase gửi e-mail kèm tệp.

## 3. Chỗ nào KHÔNG phải trao tệp (đã rà soát)

| Chỗ | Lý do không đi qua pipeline |
|---|---|
| `UseDefaultFiles` / `UseStaticFiles` / `MapFallbackToFile("index.html")` trong `Program.cs` | Chỉ phục vụ ứng dụng web đã build (wwwroot: HTML/JS/CSS/phông) – không dữ liệu tenant. Có trong allow-list của kiểm thử kiến trúc. |
| Kho lưu trữ `Storage:RootPath` | Không bao giờ là thư mục tĩnh. **Mới:** API từ chối khởi động nếu thư mục lưu trữ nằm trong wwwroot (`StorageExposureCheck`). Khoá lưu trữ do máy chủ sinh (`tenant/yyyy/MM/guid.ext`), tên tệp người dùng không chạm hệ thống tệp. |
| Đọc tệp nội bộ để phân tích (`OpenAttachmentAsync` trong phân tích hợp đồng, hồ sơ thầu, BOQ; xử lý IFC nền; đọc mẫu Excel của Report Studio) | Không trao tệp cho người dùng. Lưu ý: nội dung văn bản trích từ tài liệu được gửi tới nhà cung cấp AI đã cấu hình – được kiểm soát bởi rào chắn AI (tài liệu 09/12), không phải pipeline xuất tệp. |
| SePay webhook (`SePayWebhookController`) | Trả JSON xác nhận cho cổng thanh toán, không phải tệp (allow-list có lý do trong `ExportArchitectureTests`). |
| In từ trình duyệt (`window.print()`) ở phiếu thu/chi, kiểm kê quỹ, sổ ngân hàng, bảng kê VAT, tờ khai thuế, sổ cái, thanh lý, kiểm kê tài sản | Trình duyệt in trang đang hiển thị – máy chủ không tạo tệp nên không thể áp watermark tệp. Bảo vệ ở mức giao diện (UI watermark khi bật). Muốn kiểm soát in như tài liệu xuất thì cần chức năng "Xuất PDF để in" phía máy chủ – **chưa có** (xem §6). |

## 4. Kiểm thử tự động

- `tests/Conbase.Tests/Unit/ExportArchitectureTests.cs`
  - Reflection: mọi action trả JSON envelope `ApiResponse` hoặc `ExportActionResult`; trả `IActionResult`/`FileResult` khác là **trượt**
    (allow-list có lý do: 2 action SePay webhook). Không action nào khai báo kiểu `FileResult`.
  - Danh sách action trả tệp phải **đúng bằng** 18 endpoint của bảng §2 (thêm endpoint mới mà không kiểm kê là trượt).
  - Quét mã nguồn `src/Conbase.Api`: `File(`, `PhysicalFile(`, `new FileContentResult/FileStreamResult/PhysicalFileResult/VirtualFileResult`,
    `Results.File/Stream/Bytes`, `SendFileAsync`, `Response.Body.Write`, `UseStaticFiles`, `UseFileServer`, `UseDirectoryBrowser`… ngoài helper
    là trượt; allow-list chỉ gồm 3 dòng phục vụ SPA trong `Program.cs`. Có test tự kiểm biểu thức quét.
  - `new ExportResult(` chỉ được xuất hiện trong thư mục `Security/` (cài đặt pipeline) – module không thể tự tạo kết quả để lách pipeline.
  - Mã module/loại tài liệu khớp `ExportCatalog`; tên tệp an toàn; chặn kho lưu trữ trong wwwroot; ánh xạ mức bảo mật.
- Test host: `ExportRecorder` (`tests/Conbase.Tests/Infrastructure/RecordingExportPipeline.cs`) bọc pipeline đã đăng ký (pass-through hoặc thật),
  ghi lại mọi lần gọi và có thể **từ chối** theo người dùng (giả lập chính sách Deny Export).
- `tests/Conbase.Tests/Integration/ExportPipelineTests.cs`: danh sách đối tác / dự án / mẫu nhập đi qua pipeline với số dòng đúng, mở được bằng
  ClosedXML, đủ header; tải tài liệu giữ nguyên byte, phân loại CONFIDENTIAL từ tài liệu; người không có quyền nhận 403 và **pipeline không
  được gọi**; tài liệu chuyển sang tenant khác → 404 JSON, không xuất; khi chính sách từ chối → 422 `EXPORT_DENIED`, không byte nào rời hệ thống,
  `produce` không chạy.
- Kiểm tra trong test của từng module (dùng chung `f.Exports`): BIM (IFC, DOWNLOAD, không đổi nội dung), dự toán (XLSX, SHA-256 = byte đã giao),
  Report Studio (header pipeline), cổng chủ đầu tư (tải được ghi, 404 không chạm pipeline), cổng nhà cung cấp (chỉ chủ tệp), WBS, ngân sách,
  BOQ, đính kèm công việc, ảnh hiện trường, báo cáo tự lập (CSV + XLSX).
- E2E `web/e2e/export-pipeline.e2e.cjs`: trên giao diện desktop tải thật các tệp (Excel đối tác, Excel dự án, tài liệu PDF, báo cáo CSV…), mở
  tệp tải về (đọc XLSX bằng `xlsx`, kiểm chữ ký PDF), kiểm header `X-Export-Audit-Id` / `X-Export-Watermarked` và `Cache-Control`.

## 5. Thay đổi so với trước

- 15 action trả tệp chuyển sang `ExportResults`; bỏ mọi `File(...)` / `FileContentResult` trực tiếp. Action `BimController.File` đổi tên
  phương thức thành `VersionFile` (đường dẫn giữ nguyên).
- `Excel.File(...)` (helper Excel nội bộ) thành `Excel.Build(...)` trả `ExportFile`; nội dung workbook không đổi (cùng mã ClosedXML).
- `FileDownload` thêm `DocumentCode`, `Confidentiality`, `ProjectId` (tham số tuỳ chọn) để pipeline phân loại / ghi nhật ký.
- `StudioExportService.DownloadAsync` trả `ExportResult` (pipeline trong service; bộ đếm lượt tải và audit DOWNLOAD chỉ ghi khi pipeline cho phép).
- `EstimateReportService.ExportAsync` trả `EstimateExport(ExportResult, Sha256)`; sổ `est.EstimateExport` và header `X-Content-SHA256` dùng
  SHA-256 của **byte thực giao** (sau watermark nếu có).
- Các luồng xuất danh sách / báo cáo gọi `ExportGuard.RecordAsync` (sự kiện bảo mật DATA_EXPORT) bên trong `produce`, tức chỉ khi pipeline cho phép.
- Ảnh hiện trường trước đây `Cache-Control: private, max-age=300`; nay `private, no-store` như mọi tệp (trình duyệt không giữ bản sao).
- Middleware header bảo mật không ghi đè `Cache-Control` đã có `no-store`.

## 6. Giới hạn đã biết (trung thực)

- Hợp đồng `ExportFile` làm việc trên **toàn bộ byte** (`byte[]`): tệp lưu trữ được đọc vào bộ nhớ trước khi giao. Tài liệu ≤ 50 MB không vấn đề;
  **IFC tới 2 GB** thì mỗi lần tải chiếm bộ nhớ tương ứng. Đề xuất: mở rộng hợp đồng với tệp dạng stream cho định dạng không watermark được
  (IFC/OTHER) – cần thống nhất với pipeline trước khi đổi.
- Trình xem IFC (nội bộ và cổng chủ đầu tư) nạp chính endpoint tải IFC. Nếu pipeline gói tệp kèm sidecar (manifest) thành ZIP cho IFC thì trình
  xem sẽ không mở được – pipeline **không được** đóng gói/thay đổi IFC trên các endpoint #6 và #7 (giao IFC nguyên gốc, manifest ghi vào nhật ký).
- Audit riêng của module (ví dụ `DOWNLOAD` trên `doc.Document`, `CLIENT_DOWNLOAD`) được ghi khi module mở tệp, tức **trước** khi chính sách
  pipeline quyết định; kết quả thật (thành công / bị từ chối) nằm ở nhật ký xuất của pipeline.
- In bằng trình duyệt (§3) không đi qua pipeline – cần chức năng xuất PDF phía máy chủ nếu muốn watermark khi in.
- Mỗi yêu cầu Range tới endpoint IFC chạy pipeline lại (mỗi đoạn một bản ghi nhật ký); trình xem hiện tại tải toàn bộ một lần nên không gặp.

## Ghi chú để gộp vào tài liệu chung

**03 (bảng):** Không thêm bảng (không migration). Chỉ thêm cột/ý nghĩa: `est.EstimateExport.FileSha256` = SHA-256 của tệp **đã giao** (sau watermark nếu có).

**05 (quy tắc bảo mật):**
> Mọi tệp trao cho người dùng (xuất, tải tài liệu/đính kèm/ảnh/IFC, cổng chủ đầu tư, cổng nhà cung cấp) đi qua Export Security Pipeline sau khi
> module kiểm quyền + tenant + phạm vi; API chỉ trả tệp qua `ExportResults` (kiểm thử kiến trúc chặn mọi đường khác). Bản ghi ngoài phạm vi / tenant
> khác trả 404 và không chạm pipeline. Tệp lưu trữ không bao giờ phục vụ tĩnh: API từ chối khởi động nếu `Storage:RootPath` nằm trong wwwroot.
> Phản hồi tệp: `Cache-Control: private, no-store`, `nosniff`, tên tệp đã làm sạch. E-mail của lịch gửi báo cáo chỉ chứa liên kết, không đính kèm.

**06 (API):**
> Endpoint trả tệp (15, xem docs/27 §2) thêm header phản hồi: `X-Export-Audit-Id`, `X-Export-Watermarked` (`true|false`), `X-Export-Classification`
> (khi có), `X-Export-Notes` (mã hoá phần trăm). Khi chính sách xuất từ chối: JSON lỗi (`EXPORT_DENIED`, `EXPORT_MFA_REQUIRED`,
> `EXPORT_APPROVAL_REQUIRED`, `EXPORT_TOO_MANY_ROWS`, `EXPORT_TOO_LARGE`) thay cho tệp. Không đổi đường dẫn nào.

**07 (màn hình):** Không thêm màn hình. Tải tệp dùng tên tệp từ `Content-Disposition` của máy chủ (kể cả khi pipeline giao ZIP kèm tệp phụ).

**08 (triển khai / rollback / giới hạn):**
> Không migration. Cấu hình bắt buộc: `Storage:RootPath` phải nằm ngoài thư mục web (wwwroot) – nếu không API dừng khi khởi động với thông báo rõ.
> Reverse proxy không được cache phản hồi `/api` (đã `private, no-store`). Giới hạn: tệp lưu trữ được đọc toàn bộ vào bộ nhớ khi tải qua pipeline
> (IFC lớn tốn bộ nhớ tương ứng) – xem docs/27 §6. Rollback: hoàn nguyên commit; không có thay đổi dữ liệu.
