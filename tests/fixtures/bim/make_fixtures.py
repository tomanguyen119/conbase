#!/usr/bin/env python3
"""Generates the hand-built IFC4 test fixtures (two storeys, slabs, walls, columns, a beam) used by the S5 tests.

These are TEST FIXTURES, not demo data: they are never loaded into a database by the application. Real geometry (extruded rectangles) so the
browser viewer can render them. v2 differs from v1 by: one column removed, one wall's FireRating changed, one beam added.
Usage: python3 tests/fixtures/bim/make_fixtures.py
"""
import hashlib, os

ALPHA = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$"

def guid(name):
    h = int.from_bytes(hashlib.sha256(name.encode()).digest()[:16], "big")
    chars = []
    for _ in range(21):
        chars.append(ALPHA[h % 64]); h //= 64
    return "1" + "".join(chars)

def esc(s):
    out = []
    for ch in s:
        if ord(ch) < 128 and ch != "'" and ch != "\\":
            out.append(ch)
        elif ch == "'":
            out.append("''")
        elif ch == "\\":
            out.append("\\\\")
        else:
            out.append("\\X2\\%04X\\X0\\" % ord(ch))
    return "".join(out)

class W:
    def __init__(self):
        self.lines = []; self.n = 0
    def add(self, text):
        self.n += 1
        self.lines.append(f"#{self.n}={text};")
        return f"#{self.n}"

def build(version):
    w = W()
    person = w.add("IFCPERSON($,'Fixture',$,$,$,$,$,$)")
    org = w.add("IFCORGANIZATION($,'Conbase test',$,$,$)")
    po = w.add(f"IFCPERSONANDORGANIZATION({person},{org},$)")
    app = w.add(f"IFCAPPLICATION({org},'1.0','Conbase fixture','CBFIX')")
    oh = w.add(f"IFCOWNERHISTORY({po},{app},$,.ADDED.,$,$,$,1765670400)")
    u = [w.add("IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.)"), w.add("IFCSIUNIT(*,.AREAUNIT.,$,.SQUARE_METRE.)"),
         w.add("IFCSIUNIT(*,.VOLUMEUNIT.,$,.CUBIC_METRE.)"), w.add("IFCSIUNIT(*,.PLANEANGLEUNIT.,$,.RADIAN.)"),
         w.add("IFCSIUNIT(*,.MASSUNIT.,.KILO.,.GRAM.)")]
    units = w.add(f"IFCUNITASSIGNMENT(({','.join(u)}))")
    origin = w.add("IFCCARTESIANPOINT((0.,0.,0.))")
    dz = w.add("IFCDIRECTION((0.,0.,1.))")
    dx = w.add("IFCDIRECTION((1.,0.,0.))")
    world = w.add(f"IFCAXIS2PLACEMENT3D({origin},{dz},{dx})")
    ctx = w.add(f"IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,{world},$)")
    body = w.add(f"IFCGEOMETRICREPRESENTATIONSUBCONTEXT('Body','Model',*,*,*,*,{ctx},$,.MODEL_VIEW.,$)")
    project = w.add(f"IFCPROJECT('{guid('project')}',{oh},'{esc('Công trình kiểm thử BIM')}',$,$,$,$,({ctx}),{units})")
    site_pl = w.add(f"IFCLOCALPLACEMENT($,{world})")
    site = w.add(f"IFCSITE('{guid('site')}',{oh},'Site',$,$,{site_pl},$,$,.ELEMENT.,$,$,$,$,$)")
    bld_pl = w.add(f"IFCLOCALPLACEMENT({site_pl},{world})")
    bld = w.add(f"IFCBUILDING('{guid('building')}',{oh},'{esc('Nhà điều hành')}',$,$,{bld_pl},$,$,.ELEMENT.,$,$,$)")
    w.add(f"IFCRELAGGREGATES('{guid('agg-project')}',{oh},$,$,{project},({site}))")
    w.add(f"IFCRELAGGREGATES('{guid('agg-site')}',{oh},$,$,{site},({bld}))")

    concrete = w.add(f"IFCMATERIAL('{esc('Bê tông B25')}',$,$)")
    steel = w.add(f"IFCMATERIAL('{esc('Thép CB400')}',$,$)")

    def box(parent_pl, x, y, z, dxm, dym, h):
        p = w.add(f"IFCCARTESIANPOINT(({x:.1f},{y:.1f},{z:.1f}))")
        a = w.add(f"IFCAXIS2PLACEMENT3D({p},{dz},{dx})")
        pl = w.add(f"IFCLOCALPLACEMENT({parent_pl},{a})")
        c2 = w.add(f"IFCCARTESIANPOINT(({dxm/2:.1f},{dym/2:.1f}))")
        a2 = w.add(f"IFCAXIS2PLACEMENT2D({c2},$)")
        prof = w.add(f"IFCRECTANGLEPROFILEDEF(.AREA.,$,{a2},{dxm:.1f},{dym:.1f})")
        solid = w.add(f"IFCEXTRUDEDAREASOLID({prof},{world},{dz},{h:.1f})")
        rep = w.add(f"IFCSHAPEREPRESENTATION({body},'Body','SweptSolid',({solid}))")
        shape = w.add(f"IFCPRODUCTDEFINITIONSHAPE($,$,({rep}))")
        return pl, shape

    storeys = []
    by_storey = {}
    psets = []  # (pset, [elements])
    mats = {concrete: [], steel: []}
    for i, (name, elev) in enumerate([("Tầng 1", 0.0), ("Tầng 2", 3200.0)]):
        p = w.add(f"IFCCARTESIANPOINT((0.,0.,{elev:.1f}))")
        a = w.add(f"IFCAXIS2PLACEMENT3D({p},{dz},{dx})")
        pl = w.add(f"IFCLOCALPLACEMENT({bld_pl},{a})")
        st = w.add(f"IFCBUILDINGSTOREY('{guid('storey-%d' % i)}',{oh},'{esc(name)}',$,$,{pl},$,$,.ELEMENT.,{elev:.1f})")
        storeys.append(st)
        elems = by_storey.setdefault(st, [])
        level = i + 1
        # slab 10 x 10 m, 200 mm
        spl, sshape = box(pl, 0, 0, 0, 10000, 10000, 200)
        slab = w.add(f"IFCSLAB('{guid('slab-%d' % level)}',{oh},'{esc('Sàn tầng %d' % level)}',$,'Floor:200mm',{spl},{sshape},'S{level}',.FLOOR.)")
        elems.append(slab); mats[concrete].append(slab)
        q1 = w.add("IFCQUANTITYAREA('NetArea',$,$,100.,$)")
        q2 = w.add("IFCQUANTITYVOLUME('NetVolume',$,$,20.,$)")
        qs = w.add(f"IFCELEMENTQUANTITY('{guid('qto-slab-%d' % level)}',{oh},'Qto_SlabBaseQuantities',$,$,({q1},{q2}))")
        psets.append((qs, [slab]))
        # four walls 200 mm thick, 3 m high
        walls = []
        for k, (x, y, lx, ly) in enumerate([(0, 0, 10000, 200), (0, 9800, 10000, 200), (0, 200, 200, 9600), (9800, 200, 200, 9600)]):
            wpl, wshape = box(pl, x, y, 200, lx, ly, 3000)
            wall = w.add(f"IFCWALL('{guid('wall-%d-%d' % (level, k))}',{oh},'{esc('Tường T%d-%d' % (level, k + 1))}',$,'Basic Wall:200mm',{wpl},{wshape},'W{level}{k+1}',.STANDARD.)")
            walls.append(wall); elems.append(wall); mats[concrete].append(wall)
            length = max(lx, ly)
            ql = w.add(f"IFCQUANTITYLENGTH('Length',$,$,{length:.1f},$)")
            qv = w.add(f"IFCQUANTITYVOLUME('NetVolume',$,$,{length / 1000 * 0.2 * 3:.3f},$)")
            qa = w.add(f"IFCQUANTITYAREA('NetSideArea',$,$,{length / 1000 * 3:.3f},$)")
            qs = w.add(f"IFCELEMENTQUANTITY('{guid('qto-wall-%d-%d' % (level, k))}',{oh},'Qto_WallBaseQuantities',$,$,({ql},{qv},{qa}))")
            psets.append((qs, [wall]))
            rating = "REI 90" if (version == 2 and level == 1 and k == 0) else "REI 120"
            p1 = w.add("IFCPROPERTYSINGLEVALUE('IsExternal',$,IFCBOOLEAN(.T.),$)")
            p2 = w.add(f"IFCPROPERTYSINGLEVALUE('FireRating',$,IFCLABEL('{rating}'),$)")
            ps = w.add(f"IFCPROPERTYSET('{guid('pset-wall-%d-%d' % (level, k))}',{oh},'Pset_WallCommon',$,({p1},{p2}))")
            psets.append((ps, [wall]))
        if level == 1:
            # four columns 400 x 400, 3 m; v2 removes the last one
            cols = []
            for k, (x, y) in enumerate([(2000, 2000), (7600, 2000), (2000, 7600), (7600, 7600)]):
                if version == 2 and k == 3:
                    continue
                cpl, cshape = box(pl, x, y, 200, 400, 400, 3000)
                col = w.add(f"IFCCOLUMN('{guid('column-%d' % k)}',{oh},'{esc('Cột C%d' % (k + 1))}',$,'Column:400x400',{cpl},{cshape},'C{k+1}',.COLUMN.)")
                cols.append(col); elems.append(col); mats[concrete].append(col)
                qv = w.add("IFCQUANTITYVOLUME('NetVolume',$,$,0.48,$)")
                qs = w.add(f"IFCELEMENTQUANTITY('{guid('qto-col-%d' % k)}',{oh},'Qto_ColumnBaseQuantities',$,$,({qv}))")
                psets.append((qs, [col]))
            p = w.add(f"IFCPROPERTYSINGLEVALUE('LoadBearing',$,IFCBOOLEAN(.T.),$)")
            ps = w.add(f"IFCPROPERTYSET('{guid('pset-columns')}',{oh},'Pset_ColumnCommon',$,({p}))")
            psets.append((ps, cols))
        if level == 2 and version == 2:
            bpl, bshape = box(pl, 200, 4900, 2600, 9600, 200, 400)
            beam = w.add(f"IFCBEAM('{guid('beam-2-1')}',{oh},'{esc('Dầm D2-1')}',$,'Beam:200x400',{bpl},{bshape},'B21',.BEAM.)")
            elems.append(beam); mats[steel].append(beam)
            ql = w.add("IFCQUANTITYLENGTH('Length',$,$,9600.,$)")
            qw = w.add("IFCQUANTITYWEIGHT('NetWeight',$,$,600.,$)")
            qs = w.add(f"IFCELEMENTQUANTITY('{guid('qto-beam')}',{oh},'Qto_BeamBaseQuantities',$,$,({ql},{qw}))")
            psets.append((qs, [beam]))

    w.add(f"IFCRELAGGREGATES('{guid('agg-building')}',{oh},$,$,{bld},({','.join(storeys)}))")
    for i, st in enumerate(storeys):
        w.add(f"IFCRELCONTAINEDINSPATIALSTRUCTURE('{guid('contain-%d' % i)}',{oh},$,$,({','.join(by_storey[st])}),{st})")
    for j, (ps, els) in enumerate(psets):
        w.add(f"IFCRELDEFINESBYPROPERTIES('{guid('defby-%d-%s' % (j, ps))}',{oh},$,$,({','.join(els)}),{ps})")
    for m, els in mats.items():
        if els:
            w.add(f"IFCRELASSOCIATESMATERIAL('{guid('mat-%s' % m)}',{oh},$,$,({','.join(els)}),{m})")

    header = ["ISO-10303-21;", "HEADER;", "FILE_DESCRIPTION(('ViewDefinition [ReferenceView]'),'2;1');",
              f"FILE_NAME('conbase-fixture-v{version}.ifc','2026-12-14T00:00:00',('Conbase'),('Conbase test'),'make_fixtures.py','Conbase fixture','');",
              "FILE_SCHEMA(('IFC4'));", "ENDSEC;", "DATA;"]
    return "\n".join(header + w.lines + ["ENDSEC;", "END-ISO-10303-21;", ""])

here = os.path.dirname(os.path.abspath(__file__))
for v in (1, 2):
    with open(os.path.join(here, f"building-v{v}.ifc"), "w", encoding="ascii", newline="\n") as f:
        f.write(build(v))
print("ok")
