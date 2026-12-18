# Mô phỏng toàn luồng Conbase – bản giao việc chung cho các agent

## Mục tiêu
Một công ty xây dựng mô phỏng ("Công ty CP Xây dựng Hưng Thịnh (mô phỏng)", mã XDHT) với 20 nhân viên nhiều vai trò chạy **toàn bộ luồng nghiệp vụ thật** của Conbase cho **10 dự án từ 20 tỷ đến 2.000 tỷ VND**: cơ hội → đấu thầu → dự toán dự thầu → hợp đồng → dự toán thi công → gói thầu phụ → đấu thầu phụ → hợp đồng thầu phụ → thi công → kế hoạch / yêu cầu vật tư → mua hàng → nhập / xuất / tồn kho → nghiệm thu, thanh toán, bảo lãnh, tạm ứng, quyết toán → hạch toán, kế hoạch chi, lệnh chi … → BIM, carbon, báo cáo.

Mục đích là **kiểm thử hệ thống**: tìm lỗi thật (API lỗi 4xx/5xx không hợp lý, số liệu sai, quy trình duyệt kẹt, quyền sai, chức năng thiếu). Không phải làm cho script "xanh" bằng mọi giá.

## Môi trường (dùng chung – KHÔNG khởi động lại / dừng)
- API dev: `http://localhost:5080` (đang chạy, giới hạn tốc độ đã nới cho dev). SQL Server dev trong docker `conbase-sql` (thông tin đăng nhập dev xem `src/Conbase.Api/appsettings.Development.json`, DB `Conbase`) – chỉ được **đọc** bằng SQL để đối chiếu; mọi ghi dữ liệu phải đi qua API.
- Repo: `/home/user/conbase`. Tài liệu API: `docs/06-api.md`; controller: `src/Conbase.Api/Controllers/*.cs`; DTO/đầu vào: `src/Conbase.Application/**`. Các kịch bản E2E có sẵn `web/e2e/*.e2e.cjs` là ví dụ gọi API đã chạy được – đọc chúng để biết payload đúng.
- Thư viện: `sim/lib.cjs` (đọc kỹ đầu file). `sim.as('<key>')` → client của nhân viên mô phỏng (tự đăng nhập, gửi `X-Company-Id` của công ty mô phỏng). `sim.as('admin')` = quản trị. `sim.approveAll(instanceId)` → mỗi việc duyệt do đúng người được giao duyệt. `sim.updateState(fn)` ghi `sim/state.json` an toàn khi nhiều tiến trình.
- `sim/state.json` (do `sim/seed.cjs` tạo): `company`, `departments`, `users` (20 người: key, id, chức danh, vai trò), `partners` (chủ đầu tư theo dự án, NCC, thầu phụ, đối thủ), `workflows` (quy trình duyệt theo loại chứng từ, phạm vi công ty), `projectPlan` (10 dự án: code P01..P10, tên, giá trị, chủ đầu tư, GĐ dự án `pm`, chỉ huy trưởng `site`), `projects` (đầu ra của từng phase theo dự án).

### 20 nhân viên (key → vai trò)
gd (TGĐ, DIRECTOR) · pgd (Phó TGĐ KD, DIRECTOR+SALES) · kd1, kd2 (SALES) · qs1 (TP dự toán), qs2, qs3 (QS) · gdda1, gdda2 (PROJECT_MANAGER) · cht1, cht2, ks1 (SITE_ENGINEER) · mh1 (TP mua hàng), mh2 (PROCUREMENT) · kho1, kho2 (WAREHOUSE) · ktt (Kế toán trưởng), kt1, kt2 (ACCOUNTANT) · esg (ESG_OFFICER+VIEWER). Mọi vai trò phạm vi COMPANY = công ty mô phỏng.
**Người duyệt** theo `sim/seed.cjs` (mục quy trình): vd. PURCHASE_REQUEST: mh1 → (≥5 tỷ) gd; CONTRACT: gdda1 → song song {ktt | pgd} → (≥20 tỷ) gd. **Người trình không được là người duyệt** (máy chủ chặn) – chọn người lập chứng từ phù hợp (vd. mh2 lập PR/PO, qs2/qs3 lập dự toán, kt1/kt2 lập chứng từ kế toán, cht lập yêu cầu vật tư).
Mọi thao tác phải do **đúng người có vai trò** làm (người lập = vai trò nghiệp vụ phù hợp). Nếu vai trò không đủ quyền cho một việc hợp lý ngoài đời → đó là phát hiện, ghi lại (đừng lách bằng admin, trừ phần thiết lập danh mục hệ thống).

## Cách viết phase
Mỗi phase là một file `sim/phases/NN-ten.cjs`:
```js
const sim = require('../lib.cjs');
module.exports = {
  key: 'NN-ten',
  needs: ['...'],                     // phase phải chạy trước
  async run(code, log) {              // code = 'P01'..'P10'; log = sim.logger(...)
    const st = sim.state(); const plan = st.projectPlan.find(p => p.code === code); const prj = st.projects[code];
    // ... gọi API bằng sim.as(...); mỗi thao tác bọc sim.step(log, 'mô tả', async () => ...)
    await sim.updateState(s => { s.projects[code].<khoa> = {...}; });   // ghi đầu ra cho phase sau
  },
};
```
và một runner thử: `node sim/run.cjs <phaseKey> <code>` (đã có sẵn – xem `sim/run.cjs`).
- Quy mô theo giá trị dự án: dự án 20 tỷ vài chục dòng BOQ / vài PO; dự án 2.000 tỷ hàng trăm dòng, nhiều gói, nhiều đợt. Số liệu phải nhất quán (tổng BOQ ≈ giá trị hợp đồng, chi phí < doanh thu, giao hàng ≤ đặt hàng, thanh toán ≤ nghiệm thu …).
- **Dữ liệu mô phỏng**: khối lượng / đơn giá là giả lập hợp lý, ghi chú "(mô phỏng)". Thuế suất, tham số pháp luật, mã tài khoản: **lấy từ danh mục có sẵn trong hệ thống**, không tự đặt.
- Idempotent ở mức phase: chạy lại không tạo trùng (kiểm tra `state.projects[code].<khoa>` trước).
- Lỗi một bước không được làm sập cả phase nếu các bước sau vẫn có nghĩa (dùng `sim.step`), nhưng **dữ liệu bắt buộc cho phase sau** dùng `{ required: true }`.

## Phát triển song song
Các phase trước có thể chưa có. Để phát triển/thử, tự tạo **dự án fixture** tối thiểu bằng API với code trong state là `DEV_<tên agent>` (tên chứa "(DEV fixture)") và đầu ra giả định giống phase trước sẽ ghi; khi chạy thật, phase của bạn chỉ đọc `state.projects[code]` do phase trước ghi. Ghi rõ trong đầu file phase các khóa state bạn **đọc** và **ghi**.
Khóa state chuẩn (phase trước ghi, phase sau đọc):
- `01-cohoi-dauthau` → `opportunityId, tenderId, tenderPackageId?`
- `02-dutoan-duthau` → `bidEstimate: {id, boqId?, total}`
- `03-trungthau-hopdong` → `projectId, projectCode, mainContract: {id, contractNo, value}, guarantees: {...}`
- `04-dutoan-thicong` → `wbs: {...}, constructionBoqId, costEstimateId, budgetId, packagesPlan: [{code, name, boqItemIds, value, kind: 'SUBCONTRACT'|'MATERIAL'}]`
- `05-thauphu` → `subcontracts: [{packageCode, contractId, subcontractorId, value}]`
- `06-vattu-muahang-kho` → `warehouseId, purchaseOrders: [...], receipts: [...], issues: [...]`
- `07-thicong-nghiemthu` → `acceptances: [...], paymentClaims: [...], arInvoices: [...]`
- `08-taichinh-ketoan` → `payments: {...}, settlements: {...}, gl: {...}`
- `09-bim-carbon-baocao` → `bim: {...}, carbon: {...}, reports: {...}`

## Quy tắc bắt buộc
- **KHÔNG sửa** mã sản phẩm (`src/`, `web/`, `database/`, `tests/`), không chạy migration, không khởi động lại API/SQL, không git commit/push. Chỉ tạo/sửa file trong `sim/phases/`, `sim/fixtures/`, `sim/out/` (và file IFC/Excel mẫu trong `sim/fixtures/`).
- Không ghi mật khẩu/token vào log hay báo cáo.
- Mỗi lỗi sản phẩm tìm thấy → ghi vào `sim/out/bugs-<agent>.md`: tiêu đề, mức độ (Cao/Trung bình/Thấp), endpoint, payload tối thiểu tái hiện, kết quả thực tế vs mong đợi, bằng chứng (file:line nếu đã đọc mã). Phân biệt rõ **lỗi sản phẩm** với **lỗi script của bạn**. Không bịa lỗi; chỉ ghi khi đã tái hiện.
- Báo cáo cuối (trả lời của bạn): phase đã viết, các bước đã chạy được trên fixture (số chứng từ tạo ra, các quy trình duyệt đã đi hết), danh sách lỗi sản phẩm (tóm tắt), phần chưa làm được và lý do. Trung thực: không nói "xong" cho bước chưa chạy thật.
