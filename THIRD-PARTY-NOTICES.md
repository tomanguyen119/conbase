# Thông báo phần mềm bên thứ ba – Conbase

Tệp này liệt kê thư viện bên thứ ba có điều kiện giấy phép cần lưu ý khi phân phối Conbase dưới dạng sản phẩm thương mại proprietary.
Các thư viện còn lại dùng giấy phép MIT / Apache-2.0 / BSD (xem `web/package.json`, `*.csproj` và tệp `LICENSE` trong từng gói).

> **Pháp chế xFlow AI cần xác nhận** danh sách này trước khi phát hành thương mại.

## Project Digital Twin (S5) – viewer BIM trong trình duyệt

| Thư viện | Phiên bản | Giấy phép | Cách dùng | Nghĩa vụ |
|---|---|---|---|---|
| `web-ifc` (That Open Company / IFCjs) | 0.0.81 | **MPL-2.0** | Đọc tệp IFC và dựng hình trong trình duyệt (`web-ifc.wasm` + `web-ifc-api.js`), **dùng nguyên bản, không sửa** | Giữ thông báo giấy phép; nếu sửa tệp của web-ifc thì phải công bố mã nguồn **của các tệp đã sửa** (copyleft mức tệp). Không ảnh hưởng mã nguồn Conbase. Văn bản giấy phép đi kèm bản build: `/third-party/web-ifc-LICENSE.md` (nguồn `web/public/third-party/`) |
| `three` (three.js authors) | 0.187.0 | MIT | Hiển thị 3D, điều khiển camera (OrbitControls) | Giữ thông báo bản quyền “Copyright © 2010-2026 three.js authors”; văn bản đi kèm bản build: `/third-party/three-LICENSE.txt` |

Phiên bản được ghim chính xác trong `web/package.json` (không dùng `^`), để thay đổi giấy phép ở phiên bản sau không vào sản phẩm mà không được xem xét.

### Đã cân nhắc và **không dùng**
| Thư viện | Giấy phép | Lý do loại |
|---|---|---|
| `@xeokit/xeokit-sdk` | AGPL-3.0 (hoặc giấy phép thương mại riêng) | AGPL buộc công bố mã nguồn ứng dụng khi cung cấp qua mạng – không phù hợp sản phẩm proprietary nếu chưa mua giấy phép |
| Autodesk Platform Services Viewer | Dịch vụ đám mây có phí | Phụ thuộc đám mây APS – không đáp ứng triển khai On-Premise |
| xBIM (`Xbim.Essentials`, `Xbim.Geometry`) | CDDL-1.0 | Copyleft mức tệp + engine hình học native; thay bằng bộ đọc STEP .NET tự viết (`IfcStepReader`) |
| `@thatopen/components` | MIT | Giấy phép phù hợp nhưng không cần – viewer dùng trực tiếp web-ifc + three để giảm phụ thuộc |

### Máy chủ
Bộ đọc IFC phía máy chủ (`src/Conbase.Application/Bim/IfcStepReader.cs`) là mã của Conbase, đọc định dạng STEP (ISO 10303-21) công khai; không dùng thư viện IFC bên thứ ba.

## Report Studio – Export Engine (Phase 6, máy chủ)

| Thư viện / tài nguyên | Phiên bản | Giấy phép | Cách dùng | Nghĩa vụ |
|---|---|---|---|---|
| Phông DejaVu Sans, DejaVu Sans Bold | 2.37 | **Bitstream Vera Fonts License** (+ phần Arev: public domain) | Nhúng vào `Conbase.Infrastructure` (`Resources/Fonts/`) để in tiếng Việt trong PDF xuất ra; **không sửa** phông | Cho phép dùng/nhúng/phân phối thương mại; giữ thông báo bản quyền và giấy phép (`src/Conbase.Infrastructure/Resources/Fonts/DejaVu-LICENSE.txt`); không bán riêng tệp phông; nếu sửa phải đổi tên |
| ClosedXML | 0.104.2 | MIT | Ghi tệp Excel xuất (đã dùng ở Api, nay thêm vào Infrastructure) | Giữ thông báo bản quyền |
| DocumentFormat.OpenXml (Open XML SDK) | 3.1.1 | MIT | Điền số liệu vào mẫu Excel của người dùng (giữ định dạng/công thức/biểu đồ) | Giữ thông báo bản quyền |
| PdfPig (UglyToad.PdfPig) | 0.1.16 | Apache-2.0 | Dựng tệp PDF (`PdfDocumentBuilder`) | Giữ thông báo bản quyền và NOTICE nếu có |

## Sao kê ngân hàng .xls (V049, máy chủ)

| Thư viện | Phiên bản | Giấy phép | Cách dùng | Nghĩa vụ |
|---|---|---|---|---|
| ExcelDataReader | 3.7.0 | MIT | Đọc tệp Excel 97-2003 (BIFF, `.xls`) của sao kê ngân hàng; chỉ đọc, không có phụ thuộc khác | Giữ thông báo bản quyền |
| System.Text.Encoding.CodePages | (đi kèm .NET 8) | MIT | Bảng mã cũ (Windows-1258…) của tệp .xls / .csv | Giữ thông báo bản quyền |

Bộ đọc MT940 (`src/Conbase.Application/Finance/Mt940Parser.cs`) và bộ đọc HTML / XML Spreadsheet 2003 mang đuôi .xls là mã của Conbase.

## Thiết kế quy trình duyệt dạng sơ đồ (V094, web)

| Thư viện | Phiên bản | Giấy phép | Cách dùng | Nghĩa vụ |
|---|---|---|---|---|
| `@xyflow/react` (React Flow – webkid GmbH) | 12.12.1 (ghim chính xác) | MIT | Canvas sơ đồ quy trình duyệt (nút, đường nối, phóng to, kéo thả) | Giữ thông báo bản quyền; ẩn dòng ghi công trên canvas (`proOptions.hideAttribution`) được giấy phép MIT cho phép |
| `@xyflow/system` | 0.0.84 (đi kèm) | MIT | Lõi của React Flow | Giữ thông báo bản quyền |
| `zustand` | 4.5.7 (đi kèm) | MIT | Kho trạng thái nội bộ của React Flow | Giữ thông báo bản quyền |
| `classcat` | 5.0.5 (đi kèm) | MIT | Ghép tên lớp CSS | Giữ thông báo bản quyền |
| `d3-zoom`, `d3-drag`, `d3-selection`, `d3-interpolate`, `d3-color`, `d3-dispatch`, `d3-timer`, `d3-transition` | 3.x (đi kèm) | ISC | Phóng to / kéo trên canvas | Giữ thông báo bản quyền |
| `d3-ease` | 3.0.2 (đi kèm) | BSD-3-Clause | Đường cong chuyển động khi phóng to | Giữ thông báo bản quyền; không dùng tên tác giả để quảng bá |

## Nhận diện thương hiệu ConBase (web)

| Tài nguyên | Phiên bản | Giấy phép | Cách dùng | Nghĩa vụ |
|---|---|---|---|---|
| Phông Manrope (`@fontsource-variable/manrope`) | 5.3.2 | **SIL OFL-1.1** | Phông tiêu đề / chữ logo "ConBase" (`font-display`), đóng gói cục bộ, có bộ ký tự tiếng Việt; **không sửa** phông | Được nhúng và phân phối kèm phần mềm thương mại; giữ văn bản giấy phép (`/third-party/manrope-OFL.txt`, nguồn `web/public/third-party/`); không bán riêng tệp phông; nếu sửa phải đổi tên |
| Phông Inter (`@fontsource-variable/inter`) | 5.x | SIL OFL-1.1 | Phông nội dung (đã dùng từ trước) | Như trên |
| `lucide-react` (Lucide Contributors; phần gốc Feather – Cole Bemis) | theo `web/package.json` | ISC (phần Feather: MIT) | Bộ icon giao diện; bộ icon điều hướng ConBase (`brandIcons.ts`) dùng lại hình học lucide và tô màu thương hiệu | Giữ thông báo bản quyền (ghi ở đầu `brandIcons.ts`) |

Logo/biểu trưng ConBase (`web/src/components/brand/ConbaseLogo.tsx`, `web/public/favicon.svg`) là tài sản thương hiệu của chủ sở hữu ConBase, vẽ lại dạng vector theo bảng nhận diện do khách hàng cung cấp.
