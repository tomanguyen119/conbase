/*
 * Bước 0 – dựng công ty mô phỏng: công ty, phòng ban, 20 nhân viên + vai trò, đối tác, quy trình duyệt, danh sách 10 dự án sẽ chạy.
 *   node sim/seed.cjs          (chạy lại được: bỏ qua thứ đã có trong sim/state.json)
 * DỮ LIỆU MÔ PHỎNG – không phải dữ liệu khách hàng thật.
 */
const fs = require('fs');
const path = require('path');
const sim = require('./lib.cjs');

const STATE = process.env.SIM_STATE ? path.resolve(process.env.SIM_STATE) : path.join(__dirname, 'state.json');
if (!fs.existsSync(STATE)) fs.writeFileSync(STATE, JSON.stringify({ users: {} }, null, 2));
const PASS = sim.secret('staff'); // mật khẩu nhân viên mô phỏng – xem sim.secret
const RUN = process.env.SIM_RUN || 'HT';

// 20 nhân viên: key, họ tên, chức danh, phòng, vai trò
const PEOPLE = [
  ['gd', 'Nguyễn Văn Thịnh', 'Tổng giám đốc', 'BGD', ['DIRECTOR']],
  ['pgd', 'Trần Thị Hưng', 'Phó TGĐ kinh doanh', 'BGD', ['DIRECTOR', 'SALES']],
  ['kd1', 'Lê Minh Khang', 'Trưởng phòng kinh doanh – đấu thầu', 'PKD', ['SALES']],
  ['kd2', 'Phạm Thu Hà', 'Chuyên viên đấu thầu', 'PKD', ['SALES']],
  ['qs1', 'Hoàng Đức Anh', 'Trưởng phòng dự toán', 'PDT', ['QS']],
  ['qs2', 'Vũ Thị Lan', 'Kỹ sư dự toán', 'PDT', ['QS']],
  ['qs3', 'Đặng Quốc Bảo', 'Kỹ sư dự toán – BIM', 'PDT', ['QS']],
  ['gdda1', 'Bùi Văn Long', 'Giám đốc dự án 1', 'QLDA', ['PROJECT_MANAGER']],
  ['gdda2', 'Ngô Thị Mai', 'Giám đốc dự án 2', 'QLDA', ['PROJECT_MANAGER']],
  ['cht1', 'Đỗ Văn Hùng', 'Chỉ huy trưởng công trường 1', 'CT', ['SITE_ENGINEER']],
  ['cht2', 'Lý Thanh Sơn', 'Chỉ huy trưởng công trường 2', 'CT', ['SITE_ENGINEER']],
  ['ks1', 'Trịnh Minh Tuấn', 'Kỹ sư QA/QC – an toàn', 'CT', ['SITE_ENGINEER']],
  ['mh1', 'Phan Thị Ngọc', 'Trưởng phòng mua hàng', 'PMH', ['PROCUREMENT']],
  ['mh2', 'Đinh Văn Phúc', 'Nhân viên mua hàng', 'PMH', ['PROCUREMENT']],
  ['kho1', 'Mai Văn Toàn', 'Thủ kho trung tâm', 'KHO', ['WAREHOUSE']],
  ['kho2', 'Cao Thị Hằng', 'Thủ kho công trường', 'KHO', ['WAREHOUSE']],
  ['ktt', 'Tạ Thị Thu', 'Kế toán trưởng', 'TCKT', ['ACCOUNTANT']],
  ['kt1', 'Hồ Văn Nam', 'Kế toán công nợ – thanh toán', 'TCKT', ['ACCOUNTANT']],
  ['kt2', 'Lâm Thị Yến', 'Kế toán tổng hợp – thuế', 'TCKT', ['ACCOUNTANT']],
  ['esg', 'Dương Minh Châu', 'Phụ trách môi trường – ESG', 'BGD', ['ESG_OFFICER', 'VIEWER']],
];
const DEPTS = [ // code, name, parent, head
  ['BGD', 'Ban Tổng giám đốc', null, 'gd'], ['PKD', 'Phòng Kinh doanh – Đấu thầu', 'BGD', 'kd1'], ['PDT', 'Phòng Dự toán', 'BGD', 'qs1'],
  ['QLDA', 'Ban Quản lý dự án', 'BGD', 'gdda1'], ['CT', 'Khối Công trường', 'QLDA', 'cht1'], ['PMH', 'Phòng Mua hàng', 'BGD', 'mh1'],
  ['KHO', 'Kho – Thiết bị', 'PMH', 'kho1'], ['TCKT', 'Phòng Tài chính – Kế toán', 'BGD', 'ktt'],
];

// 10 dự án 20 tỷ → 2.000 tỷ (giá trị hợp đồng dự kiến, VND). Loại công trình chỉ để đặt tên.
const PROJECTS = [
  ['P01', 'Trường tiểu học Phú Mỹ – 3 tầng', 20e9, 'Ban QLDA huyện Phú Mỹ (mô phỏng)', 'gdda1', 'cht1'],
  ['P02', 'Nhà xưởng cơ khí KCN Tân Uyên', 45e9, 'Công ty TNHH Cơ khí Tân Uyên (mô phỏng)', 'gdda2', 'cht2'],
  ['P03', 'Trụ sở văn phòng 9 tầng Quận 7', 90e9, 'Công ty CP Đầu tư Nam Sài Gòn (mô phỏng)', 'gdda1', 'cht1'],
  ['P04', 'Bệnh viện đa khoa 200 giường', 180e9, 'Sở Y tế tỉnh Bình Dương (mô phỏng)', 'gdda2', 'cht2'],
  ['P05', 'Cầu bê tông dự ứng lực sông Bé', 260e9, 'Ban QLDA giao thông tỉnh (mô phỏng)', 'gdda1', 'cht1'],
  ['P06', 'Chung cư 25 tầng Thủ Đức', 450e9, 'Công ty CP BĐS Đông Sài Gòn (mô phỏng)', 'gdda2', 'cht2'],
  ['P07', 'Trung tâm thương mại Biên Hòa', 680e9, 'Công ty TNHH TTTM Đồng Nai (mô phỏng)', 'gdda1', 'cht1'],
  ['P08', 'Nhà máy xử lý nước thải 50.000 m³/ngày', 920e9, 'Công ty CP Môi trường Miền Nam (mô phỏng)', 'gdda2', 'cht2'],
  ['P09', 'Khu đô thị sinh thái – hạ tầng giai đoạn 1', 1350e9, 'Tập đoàn Phát triển Đô thị Xanh (mô phỏng)', 'gdda1', 'cht1'],
  ['P10', 'Tổ hợp khách sạn – căn hộ 45 tầng', 2000e9, 'Tập đoàn Du lịch Biển Vàng (mô phỏng)', 'gdda2', 'cht2'],
];
const SUPPLIERS = [
  ['Công ty CP Thép Phương Nam (mô phỏng)', 'supplier'], ['Công ty TNHH Xi măng Hà Tiên Mới (mô phỏng)', 'supplier'],
  ['Công ty CP Bê tông Thương phẩm Sài Gòn (mô phỏng)', 'supplier'], ['Công ty TNHH Gạch Đồng Tâm Việt (mô phỏng)', 'supplier'],
  ['Công ty CP Cát đá Bình Dương (mô phỏng)', 'supplier'], ['Công ty TNHH Thiết bị điện Phú Thành (mô phỏng)', 'supplier'],
  ['Công ty CP Cơ điện lạnh An Khang (mô phỏng)', 'sub'], ['Công ty TNHH Nền móng Hòa Bình Xanh (mô phỏng)', 'sub'],
  ['Công ty CP Hoàn thiện Nội thất Tân Á (mô phỏng)', 'sub'], ['Công ty TNHH PCCC Sao Việt (mô phỏng)', 'sub'],
  ['Công ty CP Kết cấu thép Đông Á (mô phỏng)', 'sub'], ['Công ty TNHH Cấp thoát nước Minh Phát (mô phỏng)', 'sub'],
  ['Công ty CP Xây dựng Đối thủ Một (mô phỏng)', 'competitor'], ['Công ty CP Xây dựng Đối thủ Hai (mô phỏng)', 'competitor'],
];

(async () => {
  const log = sim.logger('00-seed');
  const admin = sim.as('admin');
  const roles = await admin.get('/api/admin/roles');
  const roleId = code => roles.find(r => r.roleCode === code).id;

  // ---- công ty
  let st = sim.state();
  if (!st.company) {
    const companies = await admin.get('/api/admin/companies');
    let c = companies.find(x => x.companyCode === `XD${RUN}`);
    c ??= await admin.post('/api/admin/companies', { companyCode: `XD${RUN}`, companyName: 'Công ty CP Xây dựng Hưng Thịnh (mô phỏng)', shortName: 'Hưng Thịnh SIM',
      taxCode: null, address: 'TP. Thủ Dầu Một, Bình Dương (mô phỏng)', phone: null, email: null, parentCompanyId: null, baseCurrencyCode: 'VND' });
    await sim.updateState(s => { s.company = { id: c.id, code: c.companyCode, name: c.companyName }; });
    log.ok(`công ty ${c.companyCode} #${c.id}`);
  }
  st = sim.state();
  const companyId = st.company.id;
  // admin phải thuộc công ty mới để làm việc trong ngữ cảnh của nó
  const meA = await admin.get('/api/auth/me', { companyId: 1 });
  if (!meA.companies.some(x => x.id === companyId)) {
    const au = await admin.get(`/api/admin/users/${meA.userId}`, { companyId: 1 });
    await admin.put(`/api/admin/users/${meA.userId}`, { fullName: au.fullName, email: au.email, phone: au.phone ?? null, departmentId: au.departmentId ?? null,
      hrOnlineEmployeeRef: au.hrOnlineEmployeeRef ?? null, status: au.status ?? 'ACTIVE', companyIds: [...new Set([...(au.companyIds ?? meA.companies.map(x => x.id)), companyId])] }, { companyId: 1 });
    log.ok('admin được thêm vào công ty mô phỏng');
  }

  // ---- phòng ban (chưa có trưởng phòng)
  if (!st.departments) {
    const depts = {};
    for (const [code, name, parent] of DEPTS) {
      const d = await admin.post('/api/admin/departments', { departmentCode: `${code}${RUN}`, departmentName: `${name} (HT)`, parentDepartmentId: parent ? depts[parent].id : null, branchId: null, headUserId: null, status: 'ACTIVE' });
      depts[code] = { id: d.id, code: d.departmentCode, name: d.departmentName };
    }
    await sim.updateState(s => { s.departments = depts; });
    log.ok('8 phòng ban');
  }
  st = sim.state();

  // ---- 20 nhân viên + vai trò (phạm vi công ty mô phỏng)
  for (const [key, fullName, title, dept, roleCodes] of PEOPLE) {
    if (st.users[key]) continue;
    const userName = `ht.${key}`;
    let u;
    try {
      u = await admin.post('/api/admin/users', { userName, fullName, email: `${userName}@hungthinh-sim.${sim.MAIL_TLD}`, phone: null, password: sim.secret('temp'),
        userType: 'INTERNAL', partnerId: null, departmentId: st.departments[dept].id, hrOnlineEmployeeRef: null, companyIds: [companyId] });
    } catch (e) {
      // chạy lại sau khi lần trước dừng giữa chừng: người dùng đã tạo nhưng chưa kịp ghi vào state → admin đặt lại mật khẩu tạm rồi đi tiếp
      if (e.code !== 'DUPLICATE_USER') throw e;
      const found = (await admin.get(`/api/admin/users?search=${encodeURIComponent(userName)}&pageSize=50`)).items.find(x => x.userName.toLowerCase() === userName);
      if (!found) throw e;
      await admin.post(`/api/admin/users/${found.id}/reset-password`, { newPassword: sim.secret('temp') });
      u = found;
    }
    const had = new Set(((await admin.get(`/api/admin/users/${u.id}`)).roles ?? []).filter(r => r.scopeType === 'COMPANY' && r.companyId === companyId).map(r => r.roleCode));
    for (const code of roleCodes) {
      if (had.has(code)) continue; // vai trò đã gán ở lần chạy trước
      await admin.post(`/api/admin/users/${u.id}/roles`, { roleId: roleId(code), scopeType: 'COMPANY', companyId, branchId: null, departmentId: null, projectId: null, validFrom: null, validTo: null });
    }
    const t = await sim.raw('POST', '/api/auth/login', { body: { tenantCode: sim.TENANT, userName, password: sim.secret('temp') } });
    if (t.status !== 200 || !t.json?.data?.accessToken) throw new Error(`đăng nhập ${userName}: ${t.status} ${t.json?.error?.code ?? ''}`);
    const ch = await sim.raw('POST', '/api/auth/change-password', { token: t.json.data.accessToken, body: { currentPassword: sim.secret('temp'), newPassword: PASS } });
    if (ch.status !== 200) throw new Error(`đổi mật khẩu ${userName}: ${ch.status}`);
    await sim.updateState(s => { s.users[key] = { id: u.id, userName, password: PASS, fullName, title, dept, roles: roleCodes }; });
    log.ok(`nhân viên ${key} – ${fullName} (${title}) [${roleCodes.join(', ')}]`);
  }
  st = sim.state();

  // ---- trưởng phòng
  if (!st.headsSet) {
    for (const [code, , parent, head] of DEPTS) {
      const d = st.departments[code];
      await admin.put(`/api/admin/departments/${d.id}`, { departmentCode: d.code, departmentName: d.name, parentDepartmentId: parent ? st.departments[parent].id : null, branchId: null, headUserId: st.users[head].id, status: 'ACTIVE' });
    }
    await sim.updateState(s => { s.headsSet = true; });
    log.ok('gán trưởng phòng');
  }

  // ---- đối tác
  if (!st.partners) {
    const partners = { investors: {}, suppliers: [], subcontractors: [], competitors: [] };
    for (const [code, , , investor] of PROJECTS) {
      const p = await admin.post('/api/partners', { partnerName: investor, partnerType: 'ORGANIZATION', isInvestor: true, isCustomer: true, isSupplier: false, isSubcontractor: false, isCompetitor: false, status: 'ACTIVE', email: null });
      partners.investors[code] = p.id;
    }
    for (const [name, kind] of SUPPLIERS) {
      const p = await admin.post('/api/partners', { partnerName: name, partnerType: 'ORGANIZATION', isInvestor: false, isCustomer: false, isSupplier: kind === 'supplier',
        isSubcontractor: kind === 'sub', isCompetitor: kind === 'competitor', status: 'ACTIVE', email: null });
      (kind === 'supplier' ? partners.suppliers : kind === 'sub' ? partners.subcontractors : partners.competitors).push({ id: p.id, name });
    }
    await sim.updateState(s => { s.partners = partners; });
    log.ok(`đối tác: 10 chủ đầu tư, ${partners.suppliers.length} NCC, ${partners.subcontractors.length} thầu phụ, ${partners.competitors.length} đối thủ`);
  }
  st = sim.state();

  // ---- quy trình duyệt (phạm vi công ty mô phỏng, người duyệt cụ thể)
  if (!st.workflows) {
    const U = k => st.users[k].id;
    const step = (name, userKey, extra = {}) => ({ stepNo: 0, stepName: name, approvalMode: 'ANY', approverType: 'USER', approverRoleId: null, approverUserId: U(userKey),
      minAmount: null, slaHours: 48, allowDelegate: true, escalateToRoleId: null, skipIfApproved: false, managerLevel: null, quorumCount: null, conditions: [],
      allowReturn: true, requireCommentOnReject: true, ...extra });
    const lm = name => ({ ...step(name, 'gd'), approverType: 'LINE_MANAGER', approverUserId: null, managerLevel: 1 });
    const chain = (first, firstName, gdFrom) => [step(firstName, first), step('Tổng giám đốc phê duyệt', 'gd', { minAmount: gdFrom })];
    const defs = {
      PROJECT_ACTIVATION: [step('Tổng giám đốc kích hoạt dự án', 'gd')],
      BID_DECISION: chain('pgd', 'Phó TGĐ kinh doanh', 0),
      BID_FLOOR: chain('pgd', 'Phó TGĐ kinh doanh', 100e9),
      TENDER_PRICE: chain('pgd', 'Phó TGĐ kinh doanh', 100e9),
      ESTIMATE_VERSION: [step('Trưởng phòng dự toán', 'qs1'), step('Phó TGĐ kinh doanh', 'pgd', { minAmount: 50e9 })],
      COST_ESTIMATE: [step('Trưởng phòng dự toán', 'qs1'), step('Tổng giám đốc phê duyệt', 'gd', { minAmount: 50e9 })],
      ESTIMATE_ADJUSTMENT: chain('qs1', 'Trưởng phòng dự toán', 10e9),
      BOQ_MAPPING: [step('Trưởng phòng dự toán', 'qs1')],
      BUDGET: [step('Trưởng phòng dự toán', 'qs1'), step('Kế toán trưởng', 'ktt'), step('Tổng giám đốc phê duyệt', 'gd', { minAmount: 20e9 })],
      CONTRACT_APPENDIX: chain('ktt', 'Kế toán trưởng', 5e9),
      VARIATION: [step('Giám đốc dự án', 'gdda1'), step('Trưởng phòng dự toán', 'qs1'), step('Tổng giám đốc phê duyệt', 'gd', { minAmount: 2e9 })],
      CONTRACT_CLAIM: chain('ktt', 'Kế toán trưởng', 5e9),
      PURCHASE_REQUEST: [step('Trưởng phòng mua hàng', 'mh1'), step('Tổng giám đốc phê duyệt', 'gd', { minAmount: 5e9 })],
      QUOTE_AWARD: chain('mh1', 'Trưởng phòng mua hàng', 2e9),
      PURCHASE_ORDER: [step('Trưởng phòng mua hàng', 'mh1'), step('Kế toán trưởng', 'ktt', { minAmount: 500e6 }), step('Tổng giám đốc phê duyệt', 'gd', { minAmount: 5e9 })],
      ACCEPTANCE: [step('Giám đốc dự án', 'gdda1'), step('Kế toán trưởng', 'ktt', { minAmount: 1e9 })],
      PAYMENT_CLAIM: [step('Giám đốc dự án', 'gdda1'), step('Kế toán trưởng', 'ktt'), step('Tổng giám đốc phê duyệt', 'gd', { minAmount: 10e9 })],
      FINAL_SETTLEMENT: [step('Kế toán trưởng', 'ktt'), step('Tổng giám đốc phê duyệt', 'gd')],
      COST_SETTLEMENT: [step('Trưởng phòng dự toán', 'qs1'), step('Kế toán trưởng', 'ktt'), step('Tổng giám đốc phê duyệt', 'gd')],
      PAYMENT_PLAN: chain('ktt', 'Kế toán trưởng', 1e9),
      SUPPLIER_PAYMENT: [step('Kế toán trưởng', 'ktt'), step('Tổng giám đốc phê duyệt', 'gd', { minAmount: 1e9 })],
      EXPENSE_REQUEST: [lm('Trưởng bộ phận'), step('Kế toán trưởng', 'ktt')],
      TIMESHEET: [lm('Quản lý trực tiếp')],
      EXPORT_REQUEST: [step('Kế toán trưởng', 'ktt')],
    };
    const wf = {};
    for (const [doc, steps] of Object.entries(defs)) {
      const d = await admin.post('/api/workflow/definitions', { workflowCode: `HT_${doc}`.slice(0, 50), workflowName: `Hưng Thịnh – ${doc}`, documentType: doc, companyId,
        branchId: null, projectId: null, minAmount: null, maxAmount: null, priority: 10, isActive: true, steps: steps.map((s, i) => ({ ...s, stepNo: i + 1 })) });
      wf[doc] = d.id;
    }
    // Hợp đồng: sơ đồ V095 – GĐ dự án → song song (Kế toán trưởng | Phó TGĐ pháp lý-thương mại) → gộp → ≥ 20 tỷ: TGĐ
    const S = (id, name, userKey, x, y) => ({ id, type: 'approval', x, y, name, step: step(name, userKey) });
    const graph = {
      nodes: [
        { id: 'start', type: 'start', x: 0, y: 0 }, S('pm', 'Giám đốc dự án xem xét', 'gdda1', 0, 170),
        { id: 'par', type: 'parallel', x: 0, y: 340, name: 'Thẩm định song song', branches: [{ id: 'fin', label: 'Tài chính' }, { id: 'com', label: 'Thương mại' }] },
        S('ktt', 'Kế toán trưởng', 'ktt', -160, 510), S('pgd', 'Phó TGĐ kinh doanh', 'pgd', 160, 510),
        { id: 'join', type: 'join', x: 0, y: 680, name: 'Gộp nhánh' },
        { id: 'big', type: 'condition', x: 0, y: 850, name: 'Giá trị ≥ 20 tỷ', branches: [{ id: 'b', label: '≥ 20 tỷ', conditions: [{ field: 'amount', operator: 'ge', values: ['20000000000'] }] }] },
        S('gd', 'Tổng giám đốc ký duyệt', 'gd', -160, 1020),
        { id: 'ok', type: 'approved', x: 0, y: 1190 },
      ],
      edges: [
        { source: 'start', target: 'pm' }, { source: 'pm', target: 'par' }, { source: 'par', sourceHandle: 'fin', target: 'ktt' }, { source: 'par', sourceHandle: 'com', target: 'pgd' },
        { source: 'ktt', target: 'join' }, { source: 'pgd', target: 'join' }, { source: 'join', target: 'big' }, { source: 'big', sourceHandle: 'b', target: 'gd' },
        { source: 'big', sourceHandle: 'else', target: 'ok' }, { source: 'gd', target: 'ok' },
      ],
    };
    const c = await admin.post('/api/workflow/definitions', { workflowCode: 'HT_CONTRACT', workflowName: 'Hưng Thịnh – Hợp đồng (song song)', documentType: 'CONTRACT', companyId,
      branchId: null, projectId: null, minAmount: null, maxAmount: null, priority: 10, isActive: true, steps: [], graph });
    wf.CONTRACT = c.id;
    await sim.updateState(s => { s.workflows = wf; });
    log.ok(`${Object.keys(wf).length} quy trình duyệt (phạm vi công ty mô phỏng), hợp đồng dùng sơ đồ song song`);
  }

  // ---- kế hoạch 10 dự án (các agent tạo dự án thật qua cơ hội → đấu thầu → hợp đồng)
  if (!st.projectPlan) {
    await sim.updateState(s => {
      s.projectPlan = PROJECTS.map(([code, name, value, investor, pm, site]) => ({ code, name: `${name} (HT)`, value, investorPartnerId: s.partners.investors[code], investor, pm, site }));
      s.projects = {};
    });
    log.ok('kế hoạch 10 dự án 20 – 2.000 tỷ');
  }
  console.log('SEED OK');
})().catch(e => { console.error(e); process.exit(1); });
