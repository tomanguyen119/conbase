/*
 * Fixture DEV_ketoan – dự án tối thiểu để phát triển phase 08 (tài chính – kế toán) khi các phase 01–07 chưa có.
 *   node sim/fixtures/dev-ketoan.cjs
 * GHI state.projects.DEV_ketoan với các khóa giống phase 03–07 sẽ ghi:
 *   projectId, projectCode, mainContract {id, contractNo, value}, subcontracts [{packageCode, contractId, subcontractorId, value}],
 *   warehouseId, purchaseOrders [{id, poNo, supplierId, value}], receipts [{id, poId}], acceptances [{id, contractId, kind, amount}],
 *   paymentClaims [{id, contractId, kind}], arInvoices [{id}]
 * Người làm theo vai trò; việc KHÔNG vai trò nghiệp vụ nào có quyền (tạo dự án prj.project.create, lập hợp đồng ctr.contract.manage) do admin làm – ghi chú (DEV fixture).
 * DỮ LIỆU MÔ PHỎNG.
 */
const sim = require('../lib.cjs');
const CODE = process.argv[2] || 'DEV_ketoan';   // node sim/fixtures/dev-ketoan.cjs DEV_ketoan2 → fixture mới

(async () => {
  const log = sim.logger(`fixture-${CODE}`);
  await sim.updateState(s => { s.projects[CODE] ??= {}; });
  const st = sim.state();
  const F = () => sim.state().projects[CODE];
  const put = patch => sim.updateState(s => { Object.assign(s.projects[CODE], patch); });
  const admin = sim.as('admin');
  const investorId = st.partners.investors.P03;
  const sub1 = st.partners.subcontractors[1], sub2 = st.partners.subcontractors[0];
  const catalog = await sim.as('qs2').get('/api/materials/catalog');
  const uom = c => catalog.uoms.find(u => u.uomCode === c).id;

  // dự án
  if (!F().projectId) {
    let p = await admin.post('/api/projects', { projectName: 'Văn phòng điều hành kế toán (DEV fixture)', investorPartnerId: investorId, contractValue: 30e9, budgetAmount: 26e9,
      currencyCode: 'VND', startDate: '2026-12-01', plannedEndDate: '2027-12-31', projectManagerUserId: st.users.gdda1.id, description: 'DEV fixture cho phase 08 (mô phỏng)' });
    const inst = await admin.post(`/api/projects/${p.id}/submit-activation`);
    await sim.approveAll(inst);
    p = await admin.get(`/api/projects/${p.id}`);
    if (p.status !== 'ACTIVE') throw new Error(`dự án ${p.status}`);
    await put({ projectId: p.id, projectCode: p.projectCode });
    log.ok(`dự án ${p.projectCode} ACTIVE`);
  }
  const projectId = F().projectId;

  // BOQ hợp đồng (qs2 lập, quy trình duyệt)
  if (!F().boqId) {
    const qs2 = sim.as('qs2');
    let boq = await qs2.post('/api/boqs', { boqName: 'BOQ hợp đồng (DEV fixture)', boqType: 'CONTRACT', projectId, currencyCode: 'VND' });
    const items = [['A', 'Phần móng', null], ['A.1', 'Bê tông móng M300', ['M3', 2500, 2_400_000]], ['A.2', 'Cốt thép móng', ['TAN', 300, 21_000_000]],
      ['B', 'Phần thân', null], ['B.1', 'Bê tông cột dầm sàn M350', ['M3', 4000, 2_600_000]], ['B.2', 'Xây tường gạch', ['M2', 12000, 450_000]]];
    let parent = null;
    for (const [i, [no, desc, q]] of items.entries()) {
      boq = await qs2.post(`/api/boqs/${boq.id}/items`, { parentItemId: q ? parent : null, itemNo: no, itemType: q ? 'WORK' : 'SECTION', description: desc,
        uomId: q ? uom(q[0]) : null, quantity: q ? q[1] : 0, unitPrice: q ? q[2] : 0, sortOrder: i + 1 });
      if (!q) parent = boq.items.find(x => x.itemNo === no).id;
    }
    const r = await qs2.post(`/api/boqs/${boq.id}/submit-review`, { note: null });
    await sim.approveAll(r.reviewInstanceId);
    boq = await qs2.get(`/api/boqs/${boq.id}`);
    await put({ boqId: boq.id, boqItems: Object.fromEntries(boq.items.filter(x => x.itemType === 'WORK').map(x => [x.itemNo, { id: x.id, qty: x.quantity, price: x.unitPrice }])) });
    log.ok(`BOQ ${boq.id} ${boq.status}`);
  }
  const it = F().boqItems;

  // hợp đồng chính với chủ đầu tư + hợp đồng thầu phụ
  const mkContract = async (body) => {
    let c = await admin.post('/api/contracts', body);
    c = await admin.post(`/api/contracts/${c.id}/submit`);
    await sim.approveAll(c.workflowInstanceId);
    c = await admin.get(`/api/contracts/${c.id}`);
    if (c.status !== 'ACTIVE') throw new Error(`hợp đồng ${c.contractNo} ${c.status}`);
    return c;
  };
  if (!F().mainContract) {
    const c = await mkContract({ contractType: 'INVESTOR', projectId, partnerId: investorId, contractName: 'HĐ thi công văn phòng điều hành (DEV fixture)', signedDate: '2026-12-02',
      currencyCode: 'VND', originalValue: 0, vatRate: 8, advancePercent: 10, retentionPercent: 5, warrantyMonths: 24, pricingType: 'UNIT_PRICE',
      lines: Object.values(it).map(x => ({ boqItemId: x.id, quantity: x.qty, unitPrice: x.price })),
      paymentTerms: [{ description: 'Tạm ứng 10%', termType: 'ADVANCE', percent: 10, dueDays: 15 }, { description: 'Theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 85, dueDays: 30 },
        { description: 'Giữ lại bảo hành', termType: 'RETENTION_RELEASE', percent: 5, dueDays: 30 }] });
    await put({ mainContract: { id: c.id, contractNo: c.contractNo, value: c.currentValue } });
    log.ok(`HĐ chính ${c.contractNo} ${c.currentValue}`);
  }
  if (!F().subcontracts) {
    const s1 = await mkContract({ contractType: 'SUBCONTRACT', projectId, partnerId: sub1.id, contractName: 'Thầu phụ phần móng (DEV fixture)', signedDate: '2026-12-03',
      currencyCode: 'VND', originalValue: 0, vatRate: 8, advancePercent: 15, retentionPercent: 5, warrantyMonths: 12, pricingType: 'UNIT_PRICE',
      lines: [{ boqItemId: it['A.1'].id, quantity: 2500, unitPrice: 1_950_000 }],
      paymentTerms: [{ description: 'Tạm ứng 15%', termType: 'ADVANCE', percent: 15, dueDays: 7 }, { description: 'Theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 85, dueDays: 15 }] });
    const s2 = await mkContract({ contractType: 'SUBCONTRACT', projectId, partnerId: sub2.id, contractName: 'Thầu phụ xây tường (DEV fixture)', signedDate: '2026-12-03',
      currencyCode: 'VND', originalValue: 0, vatRate: 8, advancePercent: 0, retentionPercent: 5, warrantyMonths: 12, pricingType: 'UNIT_PRICE',
      lines: [{ boqItemId: it['B.2'].id, quantity: 12000, unitPrice: 360_000 }],
      paymentTerms: [{ description: 'Theo khối lượng nghiệm thu', termType: 'PROGRESS', percent: 100, dueDays: 15 }] });
    await put({ subcontracts: [{ packageCode: 'TP-MONG', contractId: s1.id, contractNo: s1.contractNo, subcontractorId: sub1.id, value: s1.currentValue, boqItemId: it['A.1'].id },
      { packageCode: 'TP-TUONG', contractId: s2.id, contractNo: s2.contractNo, subcontractorId: sub2.id, value: s2.currentValue, boqItemId: it['B.2'].id }] });
    log.ok(`HĐ thầu phụ ${s1.contractNo} ${s1.currentValue}, ${s2.contractNo} ${s2.currentValue}`);
  }

  // kho + vật tư + PO + nhập kho
  if (!F().warehouseId) {
    const wh = await sim.as('kho1').post('/api/warehouses', { warehouseName: 'Kho công trường KT (DEV fixture)', warehouseType: 'SITE', projectId, keeperUserId: st.users.kho2.id });
    await put({ warehouseId: wh.id });
  }
  if (!F().materials) {
    const mh2 = sim.as('mh2');
    const run = String(Date.now()).slice(-5);
    const cat = await mh2.post('/api/materials/categories', { categoryCode: `KT${run}`, categoryName: `Vật liệu KT (DEV fixture) ${run}`, sortOrder: 1 });
    const mk = async (name, u) => { let m = await mh2.post('/api/materials', { materialName: `${name} (DEV ketoan ${run})`, categoryId: cat.id, baseUomId: uom(u), specification: 'mô phỏng' });
      m = await mh2.post(`/api/materials/${m.id}/status`, { status: 'ACTIVE' }); return m.id; };
    await put({ materials: { steel: await mk('Thép thanh vằn CB400 D16', 'TAN'), cement: await mk('Xi măng PCB40', 'TAN') } });
  }
  if (!F().suppliers) {
    // NCC riêng của fixture (mh2 lập đối tác, TGĐ duyệt hồ sơ NCC) – không đụng NCC dùng chung của các phase khác
    const mh2 = sim.as('mh2'), gd = sim.as('gd');
    const sups = [];
    for (const name of ['NCC Thép KT (DEV fixture)', 'NCC Xi măng KT (DEV fixture)']) {
      const found = (await mh2.get(`/api/partners?search=${encodeURIComponent(name)}&pageSize=5`)).items?.find(x => x.partnerName === name);
      const p = found ?? await mh2.post('/api/partners', { partnerName: name, partnerType: 'ORGANIZATION', isInvestor: false, isCustomer: false, isSupplier: true, isSubcontractor: false, isCompetitor: false, status: 'ACTIVE', email: null });
      if (found) { sups.push({ id: p.id, name }); continue; }   // đã lập + duyệt ở lần chạy fixture trước
      await mh2.put(`/api/vendors/${p.id}/profile`, { establishedYear: 2005, charterCapital: 50e9, employeeCount: 120, supplyCapacity: 'Vật liệu xây dựng (mô phỏng)', serviceAreas: 'Miền Nam', certifications: 'ISO 9001 (mô phỏng)', rowVersion: null });
      await gd.post(`/api/vendors/${p.id}/approval`, { status: 'APPROVED', note: 'Duyệt NCC (DEV fixture)' });
      sups.push({ id: p.id, name });
    }
    await put({ suppliers: sups });
  }
  const [sup1, sup2] = F().suppliers;
  if (!F().purchaseOrders) {
    const mh2 = sim.as('mh2');
    const m = F().materials;
    const pos = [];
    for (const [sup, lines] of [[sup1, [{ materialId: m.steel, quantity: 300, unitPrice: 15_500_000, vatRate: 10 }]], [sup2, [{ materialId: m.cement, quantity: 900, unitPrice: 1_650_000, vatRate: 10 }]]]) {
      let po = await mh2.post('/api/purchase-orders', { projectId, supplierPartnerId: sup.id, currencyCode: 'VND', deliveryWarehouseId: F().warehouseId, lines });
      po = await mh2.post(`/api/purchase-orders/${po.id}/submit`);
      await sim.approveAll(po.workflowInstanceId);
      po = await mh2.get(`/api/purchase-orders/${po.id}`);
      pos.push({ id: po.id, poNo: po.poNo, supplierId: sup.id, value: po.totalAmount ?? null, status: po.status, lines: po.lines.map(l => ({ id: l.id, materialId: l.materialId, qty: l.quantity, price: l.unitPrice })) });
    }
    await put({ purchaseOrders: pos });
    log.ok(`PO ${pos.map(p => `${p.poNo} ${p.status}`).join(', ')}`);
  }
  if (!F().receipts) {
    const kho2 = sim.as('kho2');
    const rec = [];
    for (const po of F().purchaseOrders) {
      let r = await kho2.post(`/api/stock-documents/from-po/${po.id}`, { warehouseId: F().warehouseId });
      // nhận 80% đợt 1
      r = await kho2.put(`/api/stock-documents/${r.id}`, { docType: 'RECEIPT', warehouseId: F().warehouseId, poId: po.id, rowVersion: r.rowVersion,
        lines: po.lines.map(l => ({ materialId: l.materialId, quantity: Math.round(l.qty * 0.8), poLineId: l.id })) });
      r = await kho2.post(`/api/stock-documents/${r.id}/post`);
      rec.push({ id: r.id, docNo: r.docNo, poId: po.id });
    }
    await put({ receipts: rec });
    log.ok(`nhập kho ${rec.map(r => r.docNo).join(', ')}`);
  }

  // nghiệm thu thầu phụ (cht1 lập; gdda1 → ktt duyệt) + nghiệm thu chủ đầu tư + hồ sơ thanh toán CĐT
  if (!F().acceptances) {
    const cht1 = sim.as('cht1');
    const acc = [];
    const mkAcc = async (type, contractId, lines) => {
      let a = await cht1.post('/api/acceptances', { acceptanceType: type, projectId, contractId, periodFrom: '2026-12-01', periodTo: '2026-12-15', acceptanceDate: sim.today(), lines });
      a = await cht1.post(`/api/acceptances/${a.id}/submit`);
      await sim.approveAll(a.workflowInstanceId);
      a = await cht1.get(`/api/acceptances/${a.id}`);
      return a;
    };
    const [s1, s2] = F().subcontracts;
    let a = await mkAcc('SUBCONTRACTOR', s1.contractId, [{ boqItemId: s1.boqItemId, quantity: 1200, note: 'Đợt 1 (mô phỏng)' }]);
    acc.push({ id: a.id, no: a.acceptanceNo, contractId: s1.contractId, kind: 'SUBCONTRACTOR', amount: a.totalAmount, status: a.status });
    a = await mkAcc('SUBCONTRACTOR', s2.contractId, [{ boqItemId: s2.boqItemId, quantity: 4000, note: 'Đợt 1 (mô phỏng)' }]);
    acc.push({ id: a.id, no: a.acceptanceNo, contractId: s2.contractId, kind: 'SUBCONTRACTOR', amount: a.totalAmount, status: a.status });
    a = await mkAcc('INVESTOR', F().mainContract.id, [{ boqItemId: it['A.1'].id, quantity: 1200, note: 'Đợt 1' }, { boqItemId: it['A.2'].id, quantity: 150, note: 'Đợt 1' },
      { boqItemId: it['B.2'].id, quantity: 4000, note: 'Đợt 1' }]);
    acc.push({ id: a.id, no: a.acceptanceNo, contractId: F().mainContract.id, kind: 'INVESTOR', amount: a.totalAmount, status: a.status });
    await put({ acceptances: acc });
    log.ok(`nghiệm thu ${acc.map(x => `${x.no} ${x.status} ${x.amount}`).join('; ')}`);
  }
  if (!F().paymentClaims) {
    const kt1 = sim.as('kt1');
    const inv = F().acceptances.find(a => a.kind === 'INVESTOR');
    let c = await kt1.post('/api/payment-claims', { contractId: inv.contractId, acceptanceIds: [inv.id] });
    c = await kt1.post(`/api/payment-claims/${c.id}/submit`);
    await sim.approveAll(c.workflowInstanceId);
    c = await kt1.get(`/api/payment-claims/${c.id}`);
    c = await kt1.post(`/api/payment-claims/${c.id}/certify`, { certifiedAmount: c.netAmount, certifiedDate: sim.today() });
    await put({ paymentClaims: [{ id: c.id, claimNo: c.claimNo, contractId: inv.contractId, kind: 'INVESTOR', net: c.netAmount, receivableId: c.receivableId ?? null, status: c.status }] });
    log.ok(`hồ sơ thanh toán CĐT ${c.claimNo} ${c.status} ${c.netAmount}`);
  }
  console.log(JSON.stringify(F(), null, 1).slice(0, 3000));
})().catch(e => { console.error('FIXTURE FAIL', e.message, JSON.stringify(e.body ?? '').slice(0, 500)); process.exit(1); });
