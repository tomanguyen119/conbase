# 25. Watermark – hướng dẫn cấu hình cho quản trị

> Màn hình **Cài đặt → Bảo mật → Watermark** (`/settings/security/watermark`), migration **V090** (rollback `database/rollback/V090__watermark.down.sql`).
> Watermark Service dùng chung (`IWatermarkService`), được gọi từ Export Security Pipeline (`IExportSecurityPipeline`). Không phân hệ nào được tự vẽ watermark riêng.

**Watermark chỉ giúp xác định nguồn phát tán.** Nó không ngăn được chụp màn hình, chụp ảnh bằng thiết bị khác hay chép tay. Việc chặn tải hoặc chặn xuất thuộc chính sách xuất file của Export Security Pipeline (tài liệu của phần xuất file), không thuộc màn hình này.

## 1. Mặc định và nguyên tắc

- **Mặc định = TẮT.** Một doanh nghiệp chưa lưu chính sách sẽ dùng dòng *mặc định hệ thống*: không có watermark nào, file xuất giữ nguyên từng byte như trước V090.
- **Cấp hệ thống (SYSTEM):** CONBASE chưa có vai trò "quản trị nền tảng" đứng trên các doanh nghiệp, nên cấp hệ thống là dòng `sec.WatermarkPolicy` có `TenantId = NULL`.
  - Dòng này **chỉ** được tạo hoặc đổi bằng migration.
  - API từ chối mọi quy tắc có phạm vi `SYSTEM`.
  - Đơn vị vận hành có thêm một **công tắc khẩn cấp** trong cấu hình máy chủ: `Security:Watermark:Enabled` (mặc định `true`). Đặt `false` sẽ tắt mọi watermark của mọi doanh nghiệp mà không sửa dữ liệu. Màn hình cài đặt khi đó hiện cảnh báo.
- **Quyền:** `sec.watermark.manage`. Quản trị doanh nghiệp mặc định có quyền này; có thể gán cho vai trò khác ở "Vai trò & quyền".
  - Người dùng khác chỉ đọc được **watermark của chính mình**, qua `GET …/ui` và `GET …/effective`.
- **Phiên bản:**
  - Mỗi lần lưu tạo một **phiên bản mới, không sửa được**: mẫu, quy tắc và cài đặt được chụp lại.
  - Số phiên bản đi kèm quyết định watermark (`WatermarkDecision.PolicyVersion`) và được ghi vào nhật ký xuất file.
  - "Khôi phục" một phiên bản cũ = tạo phiên bản mới có cùng nội dung.
  - Thay đổi chính sách **chỉ ảnh hưởng các lần xuất sau**. File đã xuất trước đó giữ watermark cũ (§44.15).
- **Giá trị biến chỉ lấy từ máy chủ:** tài khoản đăng nhập, doanh nghiệp, đồng hồ máy chủ. Không lấy từ trình duyệt.
  - Không bao giờ đưa token, mật khẩu, OTP hay khóa bí mật vào watermark.

## 2. Thứ tự ưu tiên

`Hệ thống → Doanh nghiệp → Vai trò → Người dùng → Phân hệ → Loại tài liệu → Mức bảo mật`

- Các quy tắc khớp được áp lần lượt theo thứ tự trên. Quy tắc sau ghi đè **từng công tắc** mà nó đặt; giá trị "Kế thừa" (NULL) giữ giá trị của cấp trước.
- Trong cùng một phạm vi:
  1. Quy tắc giới hạn định dạng và/hoặc mục đích thắng quy tắc chung.
  2. Sau đó xét thứ tự trong danh sách (có nút lên/xuống).
- Vai trò đặc biệt `TENANT_ADMIN` = mọi tài khoản quản trị doanh nghiệp.
- Mẫu watermark được chọn theo quy tắc khớp cụ thể nhất có ghi mẫu.
  - Nếu không có mẫu nào, hệ thống dùng **mẫu dựng sẵn theo mức bảo mật** (§40): Nội bộ, Mật, Tối mật.
  - Tài liệu **Công khai** không có mẫu thì không có watermark.
- **Tự động đánh dấu tài liệu mật:** khi bật (mặc định bật), tài liệu Mật/Tối mật **luôn** có watermark và nhãn `CONFIDENTIAL` / `HIGHLY CONFIDENTIAL` ở đầu trang, kể cả khi mục đích đó đang tắt.
  - Với Tối mật, độ đậm tối thiểu là 25% và cỡ chữ tối thiểu là 36.

## 3. Các tab của màn hình

| Tab | Nội dung |
|---|---|
| Bật / tắt | 9 công tắc của §35 cho toàn doanh nghiệp: *Bật Watermark, Giao diện, Tài liệu xem trực tuyến, File xuất, In, Watermark động, Watermark ẩn, Tự động đánh dấu tài liệu mật, Ghi nhận lịch sử*. Mỗi công tắc có 3 lựa chọn: Theo mặc định hệ thống / Bật / Tắt. Có hiển thị trạng thái đang có hiệu lực. Tab này cũng chọn mẫu mặc định của doanh nghiệp. |
| Mẫu & thiết kế | Tối đa 20 mẫu. Mỗi mẫu có: nội dung (với nút chèn biến), đầu trang, chân trang, phông chữ, cỡ chữ (6–144 pt), màu `#RRGGBB`, độ đậm (2–100%), góc xoay (−90…90°, âm = chữ đi lên), vị trí, khoảng cách lặp (40–2000 pt), kiểu hiển thị (phủ trên / nền), logo. Có hai cách xem trước: **Xem trước nhanh** (giá trị mẫu, cập nhật ngay) và **Xem trước bằng máy chủ** (vẽ mẫu đang mở bằng bộ xử lý thật lên PNG + PDF mẫu, theo tài khoản của bạn; không lưu gì). |
| Phạm vi áp dụng | Quy tắc theo vai trò, người dùng, phân hệ, loại tài liệu, mức bảo mật × định dạng × mục đích (Giao diện, Xem trực tuyến, Xuất file, In, Tải tệp). Mỗi quy tắc có 9 công tắc 3 trạng thái và chọn được mẫu. |
| Giao diện & quyền riêng tư | Các nhóm màn hình có watermark giao diện (hoặc "Tất cả màn hình"), mẫu dùng cho giao diện. Cho phép `{USER_EMAIL}`, `{IP_ADDRESS}`, `{SESSION_ID}` (mặc định đều tắt). Văn bản bản quyền `{COPYRIGHT_TEXT}`. |
| Logo | Tải logo doanh nghiệp hoặc logo CONBASE. Chỉ nhận PNG/JPG, kiểm tra bằng **nội dung tệp** (magic bytes), ≤ 1 MB, cạnh ≤ 4096 px. Logo đã lưu trữ chỉ bị ẩn khỏi danh sách chọn; các phiên bản cũ vẫn dùng được. |
| Lịch sử phiên bản | Danh sách phiên bản: người lưu, thời điểm, ghi chú, số mẫu và số quy tắc. Có thể xem chi tiết và khôi phục. |

Thanh dưới cùng có ô **Ghi chú thay đổi** và nút **Lưu phiên bản mới**. Khi hai người cùng sửa, người lưu sau nhận lỗi `CONCURRENCY_CONFLICT` và phải tải lại trang.

## 4. Biến động (§36)

`{COMPANY_NAME} {USER_NAME} {USER_EMAIL} {USER_ID} {TENANT_NAME} {CURRENT_DATETIME} {EXPORT_DATETIME} {DOCUMENT_CODE} {DOCUMENT_CLASSIFICATION} {IP_ADDRESS} {SESSION_ID} {COPYRIGHT_TEXT}`

- Biến danh tính (tên, mã, e-mail, IP, phiên) chỉ được điền khi **Watermark động** bật.
- E-mail, IP và phiên còn cần thêm quyền cho phép ở tab "Giao diện & quyền riêng tư". Nếu chưa cho phép, máy chủ từ chối lưu mẫu dùng các biến đó.
- `{SESSION_ID}` chỉ hiện 8 ký tự đầu của mã phiên đăng nhập. Không bao giờ dùng token.
- Ngày giờ hiển thị theo giờ Việt Nam, dạng `dd/MM/yyyy HH:mm`.
- Biến lạ (ví dụ `{TOKEN}`) bị từ chối khi lưu. Văn bản sau khi thay biến được làm sạch:
  - bỏ ký tự điều khiển;
  - bỏ dấu phân cách bị thừa khi một biến rỗng;
  - tối đa 300 ký tự.

## 5. Khả năng theo định dạng (không định dạng nào được giả định hỗ trợ mọi kiểu)

| Định dạng | Cách đánh dấu | Giới hạn đã biết |
|---|---|---|
| PDF (kể cả báo cáo của Report Studio và PDF bất kỳ) | Chữ lặp chéo, lưới hoặc một vị trí (tự thu nhỏ nếu dài hơn trang); logo; đầu trang, chân trang, số trang; trang xoay 90/180/270° được xử lý đúng; dấu ẩn trong metadata; giữ bookmark. | PDF **có mật khẩu** hoặc **có form** được trả về nguyên vẹn, kèm ghi chú. Độ trong suốt dùng ExtGState; nếu không được thì dùng màu nhạt. |
| XLSX | Đầu trang và chân trang (hiện khi in, hoặc ở chế độ Page Layout); ảnh nền lặp; custom property `ConbaseWatermark`. | Excel **không in ảnh nền**, chỉ hiện trên màn hình. Công thức, pivot, biểu đồ, data validation, định dạng có điều kiện, ô gộp và cấu trúc sheet được giữ nguyên (có test so sánh từng phần). |
| DOCX | Chữ chéo kiểu watermark của Word (VML) trong header của mọi section; logo mờ; dòng chân trang. | Mỗi trang **một** dấu chéo (Word không lặp dạng lưới). Header/footer có sẵn được giữ lại. |
| PPTX | Hộp chữ khóa trên slide master (và trên layout/slide ẩn hình master). | Hiện không phân hệ nào **xuất** PPTX; chỉ áp dụng cho tệp PPTX tải về. |
| PNG / JPG | Vẽ trực tiếp lên ảnh (SkiaSharp, chạy trên Linux và Windows/IIS, không dùng System.Drawing); dấu ẩn ở PNG tEXt / JPEG COM. | JPG được nén lại (chất lượng 92) và **bỏ EXIF** (đã xoay ảnh đúng chiều trước). |
| CSV | **Không sửa nội dung**, để không hỏng việc nhập lại. Đi kèm tệp `*.README.txt` (người xuất, thời điểm, phiên bản chính sách, mức bảo mật); tên tệp được ghi chú. | Người nhận có thể tách README khỏi CSV. |
| IFC / BIM | **Không sửa mô hình.** Đi kèm manifest JSON: SHA-256, người xuất, phiên bản chính sách. | Như CSV. |
| Watermark ẩn | Metadata PDF, custom property Office, PNG tEXt / JPEG COM, dạng `conbase-wm;t=…;u=…;at=…;v=…;c=…`. | Là metadata, **xóa được** bằng công cụ thông thường. Chỉ hỗ trợ truy vết, không phải steganography. |

Watermark trên giao diện:

- Là **một ô SVG** lặp bằng CSS background, vẽ từ dữ liệu máy chủ trả về cho người đang đăng nhập.
- `aria-hidden`, `pointer-events: none`, nằm dưới menu và hộp thoại.
- Cỡ chữ trên màn hình được giới hạn 11–36 px (75% trên điện thoại), độ đậm tối đa 35%.
- Logo CONBASE chưa có bản PNG chính thức trong mã nguồn. Quản trị tải logo lên ở tab Logo với loại "Logo CONBASE".

## 6. Kiểm tra sau khi cấu hình

1. Tab "Mẫu & thiết kế" → **Xem trước bằng máy chủ** với từng định dạng và mức bảo mật cần dùng.
2. Đăng nhập bằng một tài khoản thường để kiểm tra watermark giao diện trên các màn hình đã chọn.
3. API `GET /api/security/watermark/effective?format=PDF&purpose=EXPORT&classification=CONFIDENTIAL` trả về watermark mà **chính bạn** sẽ nhận khi xuất.

## Ghi chú để gộp vào tài liệu chung

### → docs/03 (bảng dữ liệu)

| Bảng (V090) | Tương ứng §43 | Nội dung |
|---|---|---|
| `sec.WatermarkPolicy` | Security_WatermarkPolicies | Một dòng mỗi doanh nghiệp (`TenantId` duy nhất; `NULL` = mặc định hệ thống, chỉ migration ghi). `CurrentVersionNo`, `UpdatedAt/By`, `RowVersion` (khóa lạc quan). |
| `sec.WatermarkPolicyVersion` | (versioning) | Phiên bản không sửa được: `PolicyId`, `TenantId`, `VersionNo` (duy nhất theo policy), `CopyrightText`, `AllowUserEmail/IpAddress/SessionId`, `UiModules` (mã nhóm màn hình hoặc `ALL`), `UiTemplateKey`, `ChangeNote`, `CreatedAt/By`. |
| `sec.WatermarkTemplate` | Security_WatermarkTemplates | Mẫu thuộc một phiên bản: `TemplateKey` (duy nhất trong phiên bản), `ContentText`, `HeaderText`, `FooterText`, `FontFamily`, `FontSize`, `ColorHex`, `Opacity`, `RotationDegrees`, `Position`, `SpacingX/Y`, `LogoAssetId` → `sec.WatermarkAsset`, `Layer` (OVERLAY/BACKGROUND). |
| `sec.WatermarkRule` | Security_WatermarkRules | Quy tắc thuộc một phiên bản: `ScopeType` (SYSTEM…CLASSIFICATION), `ScopeValue`, `Format`, `Purpose` (NULL = tất cả), 9 cột `Enable*` bit NULL (NULL = kế thừa), `TemplateKey`, `Note`, `SortOrder`. |
| `sec.WatermarkAsset` | Security_WatermarkAssets | Logo: `AssetKind` (COMPANY_LOGO/CONBASE_LOGO), `ContentType` image/png\|jpeg, `FileSize` ≤ 1 MB, `Width/Height` ≤ 4096, `StorageKey` (kho tệp, không có URL công khai), `IsArchived`. |

Mọi cột khóa ngoại đều có index. SchemaGuard: 358 → 363 bảng. Security_ExportPolicies, Security_ExportAuditLogs và Security_DocumentClassifications thuộc Export Security Pipeline, không thuộc V090.

### → docs/05 (bảo mật, RBAC)

- Quyền mới `sec.watermark.manage` (nhóm Bảo mật). Quản trị doanh nghiệp có ngầm định; không thêm vào mẫu vai trò khác.
- Cấp SYSTEM chỉ do migration ghi, kèm công tắc vận hành `Security:Watermark:Enabled`.
- Biến watermark chỉ lấy từ danh tính phía máy chủ. E-mail, IP và phiên chỉ dùng khi chính sách cho phép. Không bao giờ có token hay mật khẩu.
- Mỗi lần lưu là một phiên bản mới. Số phiên bản được ghi vào quyết định watermark và nhật ký xuất. Đổi chính sách không áp ngược cho file đã xuất.
- Logo được kiểm tra bằng magic bytes và kích thước; chỉ người có `sec.watermark.manage` của cùng doanh nghiệp đọc được (khác doanh nghiệp → 404).
- Nhật ký `core.AuditLog`: `WATERMARK_POLICY_SAVE` (cả khi khôi phục; ghi chú nêu phiên bản gốc), `WATERMARK_ASSET_UPLOAD`, `WATERMARK_ASSET_ARCHIVE`, `WATERMARK_ASSET_RESTORE`.
- Watermark là biện pháp **truy vết**, không ngăn chụp màn hình. Kiểm soát tải/xuất nằm ở Export Security Pipeline.

### → docs/06 (API) – tiền tố `/api/security/watermark`

| Phương thức | Đường dẫn | Quyền | Mô tả |
|---|---|---|---|
| GET | `` | sec.watermark.manage | Chính sách hiện tại, mặc định hệ thống, danh mục chọn, logo, `operatorEnabled` |
| PUT | `` | sec.watermark.manage | Lưu phiên bản mới (`settings`, `templates`, `rules`, `changeNote`, `rowVersion`); 400 khi không hợp lệ, 409 `CONCURRENCY_CONFLICT` |
| GET | `/versions` | sec.watermark.manage | Lịch sử phiên bản |
| GET | `/versions/{n}` | sec.watermark.manage | Nội dung một phiên bản |
| POST | `/versions/{n}/restore` | sec.watermark.manage | Khôi phục thành phiên bản mới (`rowVersion`) |
| POST | `/preview` | sec.watermark.manage | Bản nháp hoặc chính sách hiện tại, vẽ bằng bộ xử lý thật: `decision`, `pngBase64`, `pdfBase64`, `notes`; `templateKey` = vẽ mẫu đang mở |
| GET | `/effective?module&documentType&format&classification&purpose` | đã đăng nhập | Watermark của chính người gọi cho một lần xuất ("xem trước khi xuất") |
| GET | `/ui` | đã đăng nhập | Watermark giao diện của người gọi, hoặc `null`; `Cache-Control: private, no-store` |
| GET/POST | `/assets` | sec.watermark.manage | Danh sách / tải logo (multipart `file`, `name`, `kind`) |
| GET | `/assets/{id}/content` | sec.watermark.manage | Ảnh logo (`no-store`, `nosniff`) |
| POST | `/assets/{id}/archive?archived=` | sec.watermark.manage | Lưu trữ / dùng lại |

Bổ sung vào hợp đồng dùng chung (`ExportSecurity.cs`, chỉ thêm, không đổi chữ ký cũ):

- Các thuộc tính init của `WatermarkDecision`: `Classification`, `Invisible`, `InvisibleMark`, `AuditTracking`, `ExportedBy`, `ExportedAt`.
- Record `WatermarkApplication(File, Applied, Notes)`.
- Phương thức mặc định `IWatermarkService.ApplyDetailed`.
- `WatermarkStyle.Layer`.

### → docs/07 (màn hình)

- **Cài đặt → Bảo mật → Watermark**, `/settings/security/watermark`, quyền `sec.watermark.manage`.
  - Có 6 tab: Bật/tắt, Mẫu & thiết kế, Phạm vi áp dụng, Giao diện & quyền riêng tư, Logo, Lịch sử phiên bản.
  - Lối vào: nút trên "Bảo mật tài khoản" (`/settings/security`) và "Chính sách bảo mật" (`/admin/security-policy`). Nhóm menu Hệ thống đã đủ 10 mục nên không thêm mục menu.
- **Lớp watermark giao diện** gắn trong `AppLayout` (`components/UiWatermark.tsx`).
  - Dữ liệu từ `GET /api/security/watermark/ui`; hiện theo nhóm menu của trang hoặc `ALL`.
  - Một ô SVG lặp, `aria-hidden`, không nhận click, z-index dưới menu và hộp thoại.
  - Thu nhỏ trên điện thoại; không gây tràn ngang.

### → docs/08 (triển khai, rollback, giới hạn)

- **Triển khai:** V090 tự chạy khi khởi động. Gói mới: SkiaSharp 3.119.1 + `SkiaSharp.NativeAssets.Linux.NoDependencies` (MIT; Windows/IIS dùng native asset có sẵn trong gói).
  - Phông DejaVu được nhúng vào assembly, nên không cần cài phông trên máy chủ.
  - Cấu hình: `Security:Watermark:Enabled` (mặc định true) là công tắc khẩn cấp cho toàn hệ thống.
- **Rollback:** `database/rollback/V090__watermark.down.sql`.
  - Script **từ chối** (THROW 50090, không đổi gì) khi đã có chính sách, phiên bản hoặc logo của doanh nghiệp.
  - Khi chạy được: xóa 5 bảng `sec.Watermark*`, sau đó `DELETE dbo.SchemaVersion WHERE Version = 90`.
  - Triển khai lại bản ứng dụng trước V090, hoặc đăng ký lại `NoWatermarkService`.
  - Đã thử trên bản sao (xem báo cáo của agent).
- **Giới hạn:**
  - XLSX: ảnh nền không được in.
  - DOCX: một dấu chéo mỗi trang.
  - PDF có mật khẩu hoặc có form: giữ nguyên.
  - JPG: bỏ EXIF.
  - PPTX: chưa có chức năng xuất.
  - Watermark ẩn là metadata, xóa được.
  - CSV/IFC: không đánh dấu trong nội dung, chỉ kèm README/manifest.
  - Logo CONBASE chính thức chưa có trong mã nguồn.
  - Watermark không ngăn chụp màn hình.
