/*
 * Phase 00 – Thiết lập tài chính cho công ty mô phỏng (chạy một lần, idempotent; `code` bất kỳ – không phụ thuộc dự án).
 *   node sim/run.cjs 00-thietlap-taichinh P01
 * ĐỌC  : state.company, state.users
 * GHI  : state.finance = { fiscalYears, periods, chart: {accounts, roles}, bankAccounts: {VCB, BIDV, TCB, CASH}, gl: {enabled, startDate, openingEntryId}, findings }
 * Người làm: ktt (Kế toán trưởng) thiết lập hệ thống tài khoản / ngân hàng / bật định khoản; kt2 (KT tổng hợp) nhập số dư đầu kỳ;
 * admin chỉ dùng cho kỳ kế toán nếu vai trò kế toán không có quyền (ghi phát hiện).
 * DỮ LIỆU MÔ PHỎNG: số tài khoản ngân hàng, số dư đầu kỳ, vốn góp là giả lập. Mã tài khoản lấy từ hệ thống tài khoản TT99 do hệ thống nạp.
 */
const sim = require('../lib.cjs');

const GL_START = '2026-12-01';           // ngày bắt đầu ghi sổ trên Conbase (số dư đầu kỳ tại 30/11/2026)
const OPEN_DATE = '2026-11-30';
const BANKS = [ // key, mã, ngân hàng, chi nhánh, số TK, loại, số dư đầu kỳ, số dư tối thiểu
  ['VCB', 'HT-VCB', 'Vietcombank', 'CN Bình Dương', '0281000123456', 'BANK', 320e9, 2e9],
  ['BIDV', 'HT-BIDV', 'BIDV', 'CN Thủ Dầu Một', '65010001234567', 'BANK', 210e9, 1e9],
  ['TCB', 'HT-TCB', 'Techcombank', 'CN Sài Gòn', '19036612345678', 'BANK', 95e9, 0],
  ['CASH', 'HT-QUY', null, null, null, 'CASH', 1.8e9, 0],
];

module.exports = {
  key: '00-thietlap-taichinh',
  needs: [],
  async run(code, log) {
    const st = sim.state();
    const fin = st.finance ?? {};
    const ktt = sim.as('ktt'), kt2 = sim.as('kt2'), admin = sim.as('admin');
    const save = patch => sim.updateState(s => { s.finance = { ...(s.finance ?? {}), ...patch }; Object.assign(fin, patch); });
    const findings = fin.findings ?? [];
    const finding = async f => { if (!findings.includes(f)) { findings.push(f); await save({ findings }); } };

    // ---- 1. Kỳ kế toán năm 2026, 2027 (tháng). Thử bằng Kế toán trưởng trước.
    await sim.step(log, 'kỳ kế toán 2026–2027', async () => {
      let periods = null;
      const r = await ktt.raw('GET', '/api/admin/fiscal-periods');
      let who = ktt;
      if (r.status === 403) {
        await finding('Vai trò ACCOUNTANT (kế toán trưởng) không có quyền core.period.manage – không tự tạo/khóa kỳ kế toán được; phải nhờ quản trị.');
        who = admin;
      }
      for (const year of [2026, 2027]) await who.post('/api/admin/fiscal-periods/generate', { year });
      periods = await who.get('/api/admin/fiscal-periods');
      const mine = periods.filter(p => /^202[67]-/.test(p.periodCode));
      if (mine.length < 24) throw new Error(`chỉ có ${mine.length} kỳ 2026–2027`);
      await save({ fiscalYears: [2026, 2027], periods: Object.fromEntries(mine.map(p => [p.periodCode, p.id])), periodsBy: who.key });
      // Kế toán xem được kỳ (dùng cho khấu hao / nhân công) qua /api/finance/fiscal-periods?
      const seen = await kt2.get('/api/finance/fiscal-periods');
      if (seen.length < 24) throw new Error(`kế toán chỉ thấy ${seen.length} kỳ qua /api/finance/fiscal-periods`);
    });

    // ---- 2. Hệ thống tài khoản TT99 (nạp từ hệ thống) + vai trò định khoản
    await sim.step(log, 'hệ thống tài khoản TT99 + vai trò định khoản', async () => {
      let s = await ktt.get('/api/gl/setting');
      if (s.regime !== 'TT99') throw new Error(`chế độ kế toán ${s.regime} ≠ TT99`);
      if (s.accountCount === 0) await ktt.post('/api/gl/accounts/seed');
      s = await ktt.get('/api/gl/setting');
      const accounts = await ktt.get('/api/gl/accounts');
      const roles = await ktt.get('/api/gl/roles');
      const invalid = roles.filter(r => !r.valid);
      if (invalid.length) {
        // gán tài khoản mặc định của hệ thống cho vai trò chưa hợp lệ (không tự đặt mã)
        const byCode = Object.fromEntries(accounts.map(a => [a.code, a]));
        const set = invalid.filter(r => byCode[r.defaultAccount]?.isPostable).map(r => ({ roleCode: r.roleCode, accountId: byCode[r.defaultAccount].id }));
        if (set.length) await ktt.put('/api/gl/roles', set);
      }
      const roles2 = await ktt.get('/api/gl/roles');
      const still = roles2.filter(r => !r.valid).map(r => r.roleCode);
      const need = ['1111', '1121', '131', '1331', '152', '1541', '1544', '1548', '331', '33311', '337', '4111', '5112', '632', '911'];
      const missing = need.filter(c => !accounts.some(a => a.code === c));
      const tp = accounts.filter(a => a.code.startsWith('154')).map(a => `${a.code}${a.trackProject ? '(theo dự án)' : ''}`);
      await save({ chart: { accounts: accounts.length, roles: roles2.length, invalidRoles: still, wip: tp,
        ids: Object.fromEntries(accounts.filter(a => need.includes(a.code) || a.code === '4211').map(a => [a.code, a.id])) } });
      if (missing.length) throw new Error(`thiếu tài khoản TT99: ${missing.join(', ')}`);
      if (still.length) throw new Error(`vai trò định khoản chưa gán: ${still.join(', ')}`);
      log.ok(`TT99: ${accounts.length} tài khoản, ${roles2.length} vai trò; TK 154: ${tp.join(', ')}`);
    }, { required: true });

    // ---- 3. Tài khoản ngân hàng + quỹ tiền mặt
    await sim.step(log, 'tài khoản ngân hàng + quỹ tiền mặt', async () => {
      const list = await ktt.get('/api/bank-accounts');
      const items = list.items ?? list;
      const banks = { ...(fin.bankAccounts ?? {}) };
      for (const [key, accountCode, bankName, bankBranch, accountNo, type, opening, min] of BANKS) {
        let b = items.find(x => x.accountCode === accountCode);
        b ??= await ktt.post('/api/bank-accounts', { accountCode, bankName, bankBranch, accountNo, accountName: st.company.name, currencyCode: 'VND',
          openingBalance: opening, openingDate: OPEN_DATE, minimumBalance: min, accountType: type });
        banks[key] = { id: b.id, code: b.accountCode, type };
      }
      await save({ bankAccounts: banks });
      const all = await Promise.all(Object.values(banks).map(b => kt2.get(`/api/bank-accounts/${b.id}`)));
      log.ok(`ngân hàng/quỹ: ${all.map(b => `${b.accountCode}=${b.balance.toLocaleString('vi-VN')}`).join('; ')}`);
    }, { required: true });

    // ---- 4. Xem trước + bật định khoản tự động từ 01/12/2026
    await sim.step(log, 'bật định khoản tự động', async () => {
      let s = await ktt.get('/api/gl/setting');
      if (!s.enabled) {
        const pv = await ktt.post('/api/gl/preview', { startDate: GL_START });
        log.ok(`xem trước: ${pv.entryCount} bút toán, ${pv.issueCount ?? pv.issues?.length ?? 0} vấn đề`);
        const run = await ktt.post('/api/gl/enable', { startDate: GL_START, confirm: true });
        log.ok(`bật định khoản: run ${run.status} ${run.entryCount} bút toán, ${run.issueCount} vấn đề`);
        s = await ktt.get('/api/gl/setting');
      }
      await save({ gl: { ...(fin.gl ?? {}), enabled: s.enabled, startDate: s.startDate } });
      if (!s.enabled) throw new Error('định khoản tự động chưa bật');
    }, { required: true });

    // ---- 5. Số dư đầu kỳ (bút toán OPENING) – kt2 lập theo gợi ý tiền + vốn góp/lợi nhuận lũy kế
    await sim.step(log, 'số dư đầu kỳ', async () => {
      if (fin.gl?.openingEntryId) return;
      const ent = await kt2.get('/api/gl/entries?kind=OPENING&pageSize=50');
      const existing = (ent.items ?? []).find(e => e.kind === 'OPENING' && !e.reversed);
      if (existing) { await save({ gl: { ...fin.gl, openingEntryId: existing.id } }); return; }
      const sug = await kt2.get('/api/gl/opening-suggestion');
      const cashLines = sug.lines.filter(l => l.bankAccountId);   // bỏ dòng đối ứng tạm, thay bằng vốn/lợi nhuận
      const debit = cashLines.reduce((a, l) => a + l.debit - l.credit, 0);
      const expected = BANKS.reduce((a, b) => a + b[6], 0);
      if (Math.round(debit) !== Math.round(expected)) throw new Error(`gợi ý số dư tiền ${debit} ≠ tổng số dư đầu kỳ ngân hàng/quỹ ${expected}`);
      const ids = fin.chart.ids;
      const capital = 500e9;
      const lines = [...cashLines,
        { accountId: ids['4111'], debit: 0, credit: capital, description: 'Vốn góp chủ sở hữu (mô phỏng)' },
        { accountId: ids['4211'], debit: 0, credit: debit - capital, description: 'LNST chưa phân phối lũy kế (mô phỏng)' }];
      const e = await kt2.post('/api/gl/entries', { kind: 'OPENING', description: 'Số dư đầu kỳ 30/11/2026 (mô phỏng)', lines });
      await save({ gl: { ...fin.gl, openingEntryId: e.id, openingEntryNo: e.entryNo } });
      log.ok(`bút toán số dư đầu kỳ ${e.entryNo}: ${lines.length} dòng, tổng Nợ ${debit.toLocaleString('vi-VN')}`);
    });

    // ---- 6. Kiểm tra: cân đối thử cân, đối chiếu, sổ tiền gửi khớp
    await sim.step(log, 'kiểm tra cân đối thử + đối chiếu', async () => {
      const tb = await kt2.get(`/api/gl/reports/trial-balance?from=${GL_START}&to=${sim.today()}`);
      if (!tb.balanced) throw new Error('bảng cân đối thử không cân');
      const rc = await kt2.get('/api/gl/reconciliation');
      const s = await kt2.get('/api/gl/setting');
      await save({ gl: { ...fin.gl, checkedAt: new Date().toISOString(), issueCount: s.issueCount } });
      log.ok(`cân đối thử cân; vấn đề định khoản: ${s.issueCount}; đối chiếu: ${JSON.stringify(rc).slice(0, 300)}`);
    });
  },
};
