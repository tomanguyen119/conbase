// Generates SQL DDL + documentation from conbase.model.mjs.  Usage: node database/model/generate.mjs
import { writeFileSync, mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { modules } from './conbase.model.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const migDir = join(root, 'database', 'migrations');
const docDir = join(root, 'docs');
mkdirSync(migDir, { recursive: true });
mkdirSync(docDir, { recursive: true });

const TYPES = {
  id: 'bigint', int: 'int', smallint: 'smallint', bit: 'bit', date: 'date', dt: 'datetime2(3)', dec: 'decimal(18,4)',
  money: 'decimal(19,4)', qty: 'decimal(19,6)', pct: 'decimal(9,4)', code: 'nvarchar(50)', name: 'nvarchar(255)',
  text: 'nvarchar(max)', guid: 'uniqueidentifier',
};

function parseCol(spec) {
  const m = spec.match(/^(\w+)\s+(enum\([^)]*\)|[\w(),]+?)(\?)?(?:\s*=(.+?))?(?:\s*>([\w.]+))?$/);
  if (!m) throw new Error('Bad column spec: ' + spec);
  const [, name, rawType, nullable, def, fk] = m;
  let sqlType, enumValues = null;
  if (rawType.startsWith('enum(')) {
    enumValues = rawType.slice(5, -1).split(',').map((s) => s.trim());
    sqlType = 'nvarchar(30)';
  } else if (/^str\d+$/.test(rawType)) sqlType = `nvarchar(${rawType.slice(3)})`;
  else if (/^bin\d+$/.test(rawType)) sqlType = `varbinary(${rawType.slice(3)})`;
  else if (/^decimal\(\d+,\d+\)$/.test(rawType)) sqlType = rawType;
  else if (TYPES[rawType]) sqlType = TYPES[rawType];
  else throw new Error(`Unknown type ${rawType} in ${spec}`);
  return { name, sqlType, nullable: !!nullable, def: def?.trim(), fk, enumValues, logicalType: rawType };
}

function standardCols(kind) {
  const c = (s) => parseCol(s);
  const head = [], tail = [];
  if (kind !== 'sys') head.push(c('TenantId id >core.Tenant'));
  if (kind === 'biz') head.push(c('CompanyId id >core.Company'));
  if (kind === 'log') tail.push(c('CreatedAt dt=sysutcdatetime()'));
  if (['biz', 'ten', 'line'].includes(kind)) {
    tail.push(c('CreatedAt dt=sysutcdatetime()'), c('CreatedBy id? >core.AppUser'), c('UpdatedAt dt?'), c('UpdatedBy id? >core.AppUser'));
    if (kind !== 'line') tail.push(c('IsDeleted bit=0'));
    tail.push({ name: 'RowVersion', sqlType: 'rowversion', nullable: false, std: true });
  }
  head.forEach((x) => (x.std = true));
  tail.forEach((x) => (x.std = true));
  return { head, tail };
}

const tables = [];
for (const mod of modules) {
  for (const t of mod.tables) {
    const own = t.cols.map(parseCol);
    const ownNames = new Set(own.map((c) => c.name));
    const { head, tail } = standardCols(t.kind);
    const cols = [
      ...head.filter((c) => !ownNames.has(c.name)),
      ...own,
      ...tail.filter((c) => !ownNames.has(c.name)),
    ];
    tables.push({ ...t, schema: mod.schema, module: mod, full: `${mod.schema}.${t.name}`, cols,
      hasIsDeleted: cols.some((c) => c.name === 'IsDeleted') });
  }
}
const tableSet = new Set(tables.map((t) => t.full));

// ---------------------------------------------------------------- validation
const errors = [];
for (const t of tables) {
  const names = new Set();
  for (const c of t.cols) {
    if (names.has(c.name)) errors.push(`${t.full}: duplicate column ${c.name}`);
    names.add(c.name);
    if (c.fk && !tableSet.has(c.fk)) errors.push(`${t.full}.${c.name}: FK target ${c.fk} not found`);
  }
  for (const u of [...(t.uniques || []), ...(t.indexes || [])]) {
    const cs = Array.isArray(u) ? u : u.cols;
    for (const cn of cs) if (!names.has(cn)) errors.push(`${t.full}: index column ${cn} not found`);
  }
}
if (errors.length) { console.error(errors.join('\n')); process.exit(1); }

// ---------------------------------------------------------------- SQL
const q = (full) => full.split('.').map((p) => `[${p}]`).join('.');
const short = (t) => `${t.schema}_${t.name}`;
const header = (title) => `-- =============================================================================\n-- CONBASE – ${title}\n-- GENERATED from database/model/conbase.model.mjs – DO NOT EDIT BY HAND\n-- =============================================================================\nSET ANSI_NULLS ON;\nSET QUOTED_IDENTIFIER ON;\nGO\n`;

let sqlSchemas = header('V001 schemas');
for (const mod of modules) sqlSchemas += `IF SCHEMA_ID(N'${mod.schema}') IS NULL EXEC(N'CREATE SCHEMA [${mod.schema}]');\nGO\n`;
sqlSchemas += `IF SCHEMA_ID(N'rpt') IS NULL EXEC(N'CREATE SCHEMA [rpt]');\nGO\n`;

let sqlTables = header('V002 tables');
let sqlCons = header('V003 foreign keys, unique keys, indexes');
let fkCount = 0, ixCount = 0, ckCount = 0;

for (const t of tables) {
  const lines = [`    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_${short(t)}] PRIMARY KEY CLUSTERED`];
  for (const c of t.cols) {
    let l = `    [${c.name}] ${c.sqlType} ${c.nullable ? 'NULL' : 'NOT NULL'}`;
    if (c.def !== undefined) l += ` CONSTRAINT [DF_${short(t)}_${c.name}] DEFAULT (${c.def})`;
    lines.push(l);
  }
  for (const comp of t.computed || []) lines.push(`    ${comp.replace(/^(\w+)/, '[$1]')}`);
  let n = 0;
  for (const c of t.cols.filter((c) => c.enumValues)) {
    lines.push(`    CONSTRAINT [CK_${short(t)}_${c.name}] CHECK ([${c.name}] IN (${c.enumValues.map((v) => `N'${v}'`).join(', ')}))`);
    ckCount++;
  }
  for (const ck of t.checks || []) { lines.push(`    CONSTRAINT [CK_${short(t)}_${++n}] CHECK (${ck})`); ckCount++; }
  sqlTables += `IF OBJECT_ID(N'${t.full}', N'U') IS NULL\nCREATE TABLE ${q(t.full)} (\n${lines.join(',\n')}\n);\nGO\n`;

  // foreign keys
  for (const c of t.cols.filter((c) => c.fk)) {
    const fkName = `FK_${short(t)}_${c.name}`;
    sqlCons += `IF OBJECT_ID(N'${t.schema}.${fkName}', N'F') IS NULL ALTER TABLE ${q(t.full)} ADD CONSTRAINT [${fkName}] FOREIGN KEY ([${c.name}]) REFERENCES ${q(c.fk)}([Id]);\n`;
    fkCount++;
  }
  // unique keys
  const leading = new Set();
  (t.uniques || []).forEach((u, i) => {
    const cs = Array.isArray(u) ? u : u.cols;
    const where = Array.isArray(u) ? (t.hasIsDeleted ? 'IsDeleted = 0' : null) : u.where;
    const ix = `UX_${short(t)}_${i + 1}`;
    sqlCons += `IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'${ix}' AND object_id = OBJECT_ID(N'${t.full}')) CREATE UNIQUE NONCLUSTERED INDEX [${ix}] ON ${q(t.full)} (${cs.map((x) => `[${x}]`).join(', ')})${where ? ` WHERE ${where}` : ''};\n`;
    leading.add(cs[0]); ixCount++;
  });
  (t.indexes || []).forEach((cs, i) => {
    const ix = `IX_${short(t)}_${i + 1}`;
    sqlCons += `IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'${ix}' AND object_id = OBJECT_ID(N'${t.full}')) CREATE NONCLUSTERED INDEX [${ix}] ON ${q(t.full)} (${cs.map((x) => `[${x}]`).join(', ')});\n`;
    leading.add(cs[0]); ixCount++;
  });
  // index every FK column (except audit users) not already leading an index
  for (const c of t.cols.filter((c) => c.fk && !['CreatedBy', 'UpdatedBy'].includes(c.name) && !leading.has(c.name))) {
    const ix = `IX_${short(t)}_${c.name}`;
    sqlCons += `IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'${ix}' AND object_id = OBJECT_ID(N'${t.full}')) CREATE NONCLUSTERED INDEX [${ix}] ON ${q(t.full)} ([${c.name}]);\n`;
    ixCount++;
  }
  sqlCons += 'GO\n';
}

writeFileSync(join(migDir, 'V001__schemas.sql'), sqlSchemas);
writeFileSync(join(migDir, 'V002__tables.sql'), sqlTables);
writeFileSync(join(migDir, 'V003__constraints.sql'), sqlCons);

// ---------------------------------------------------------------- docs: table catalogue
let md = `# CONBASE – Danh mục bảng cơ sở dữ liệu\n\n> Tự sinh từ \`database/model/conbase.model.mjs\`. Không sửa tay.\n\n`;
md += `**Tổng quan:** ${modules.length} schema · ${tables.length} bảng · ${fkCount} khóa ngoại · ${ixCount} unique/index · ${ckCount} ràng buộc CHECK\n\n`;
md += `Quy ước cột chuẩn theo loại bảng:\n\n| Loại | Cột chuẩn tự thêm |\n|---|---|\n| biz | Id, TenantId, CompanyId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, RowVersion |\n| ten | Id, TenantId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, RowVersion |\n| line | Id, TenantId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, RowVersion (dòng chi tiết – theo vòng đời chứng từ cha) |\n| log | Id, TenantId, CreatedAt (chỉ thêm, không sửa) |\n| sys | Id (danh mục toàn hệ thống) |\n\n`;
md += `## Mục lục\n\n| Module | Schema | Giai đoạn | Số bảng |\n|---|---|---|---|\n`;
for (const mod of modules) md += `| ${mod.code} – ${mod.title} | \`${mod.schema}\` | ${mod.phase} | ${mod.tables.length} |\n`;
for (const mod of modules) {
  md += `\n## ${mod.code} – ${mod.title} (\`${mod.schema}\`, giai đoạn ${mod.phase})\n`;
  for (const t of tables.filter((x) => x.module === mod)) {
    md += `\n### \`${t.full}\` <sub>${t.kind}</sub>\n${t.desc}\n\n| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |\n|---|---|---|---|---|\n`;
    md += `| Id | bigint identity | | | PK |\n`;
    for (const c of t.cols.filter((c) => !c.std || c.name === 'TenantId' || c.name === 'CompanyId')) {
      const ref = c.fk ? `→ \`${c.fk}\`` : c.enumValues ? c.enumValues.join(' · ') : '';
      md += `| ${c.name} | ${c.sqlType} | ${c.nullable ? '✓' : ''} | ${c.def ? c.def.replace(/\|/g, '\\|') : ''} | ${ref} |\n`;
    }
    for (const comp of t.computed || []) md += `| ${comp.split(' ')[0]} | computed | | | \`${comp.replace(/^\w+ AS /, '').replace(/\|/g, '\\|')}\` |\n`;
    const uq = (t.uniques || []).map((u) => (Array.isArray(u) ? `(${u.join(', ')})` : `(${u.cols.join(', ')}) WHERE ${u.where}`));
    if (uq.length) md += `\n**Unique:** ${uq.join('; ')}\n`;
    if (t.checks?.length) md += `\n**Check:** ${t.checks.map((c) => '`' + c + '`').join('; ')}\n`;
  }
}
writeFileSync(join(docDir, '03-database-tables.md'), md);

// ---------------------------------------------------------------- docs: ERD (Mermaid)
const ent = (t) => `${t.schema}_${t.name}`;
let erd = `# CONBASE – ERD\n\n> Tự sinh từ mô hình dữ liệu. Cột audit chuẩn (TenantId, CreatedAt, …) được lược bỏ để dễ đọc.\n\n`;
// module dependency map
const deps = new Map();
for (const t of tables) for (const c of t.cols.filter((c) => c.fk && !c.std)) {
  const target = c.fk.split('.')[0];
  if (target !== t.schema) {
    const k = `${t.schema}->${target}`;
    deps.set(k, (deps.get(k) || 0) + 1);
  }
}
erd += `## 1. Bản đồ phụ thuộc giữa các module (số khóa ngoại liên module)\n\n\`\`\`mermaid\nflowchart LR\n`;
for (const mod of modules) erd += `  ${mod.schema}["${mod.code} ${mod.schema}"]\n`;
for (const [k, v] of deps) { const [a, b] = k.split('->'); erd += `  ${a} -->|${v}| ${b}\n`; }
erd += '```\n';
let sec = 2;
for (const mod of modules) {
  const mine = tables.filter((t) => t.module === mod);
  erd += `\n## ${sec++}. ${mod.code} – ${mod.title}\n\n\`\`\`mermaid\nerDiagram\n`;
  const external = new Set();
  for (const t of mine) {
    erd += `  ${ent(t)} {\n    bigint Id PK\n`;
    for (const c of t.cols.filter((c) => !c.std)) {
      const ty = c.enumValues ? 'enum' : c.logicalType.replace(/[^a-zA-Z0-9]/g, '');
      erd += `    ${ty} ${c.name}${c.fk ? ' FK' : ''}\n`;
    }
    erd += '  }\n';
  }
  for (const t of mine) for (const c of t.cols.filter((c) => c.fk && !c.std)) {
    const target = tables.find((x) => x.full === c.fk);
    if (target.module !== mod) external.add(target);
    erd += `  ${ent(target)} ||--o{ ${ent(t)} : "${c.name}"\n`;
  }
  erd += '```\n';
}
writeFileSync(join(docDir, '04-erd.md'), erd);

console.log(`OK: ${modules.length} schemas, ${tables.length} tables, ${fkCount} FKs, ${ixCount} indexes, ${ckCount} checks`);
