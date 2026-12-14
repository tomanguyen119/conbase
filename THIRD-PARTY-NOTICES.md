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
