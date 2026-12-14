import * as THREE from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { IFCRELCONTAINEDINSPATIALSTRUCTURE, IfcAPI } from 'web-ifc';
import wasmUrl from 'web-ifc/web-ifc.wasm?url';
import type { CameraState } from './labels';

/**
 * The browser side of the digital twin: reads the IFC file of a processed version with web-ifc (MPL-2.0, used unmodified) and draws it with three.js
 * (MIT). Elements are addressed by IFC GlobalId – the same key the server uses for links – so selection, hiding, isolation and status colours line up
 * with ERP data. Rendering is on demand (no continuous loop) to stay light on site laptops and tablets.
 */
export interface LoadResult { elements: number; storeys: number; ms: number }
export interface PickResult { globalId: string; expressId: number; point: [number, number, number] }

const highlight = new THREE.MeshLambertMaterial({ color: 0xfacc15, emissive: 0x6b4f00, side: THREE.DoubleSide });

export class BimScene {
  readonly renderer: THREE.WebGLRenderer;
  readonly scene = new THREE.Scene();
  readonly camera: THREE.PerspectiveCamera;
  readonly controls: OrbitControls;
  private readonly api = new IfcAPI();
  private modelId: number | null = null;
  private readonly byGuid = new Map<string, THREE.Group>();
  private readonly guidByExpress = new Map<number, string>();
  private readonly original = new Map<THREE.Mesh, THREE.Material>();
  private readonly colorCache = new Map<string, THREE.Material>();
  private readonly storeyMembers = new Map<number, string[]>();
  private readonly root = new THREE.Group();
  private readonly measureGroup = new THREE.Group();
  private readonly ro: ResizeObserver;
  private selected = new Set<string>();
  private colors: Map<string, string> | null = null;
  private frame = 0;
  private sectionPlane: THREE.Plane | null = null;
  /** X-ray: while focusing on a selection, every other element is drawn see-through so elements inside walls stay visible. */
  private xray = false;
  private readonly ghostCache = new Map<THREE.Material, THREE.Material>();
  bounds = new THREE.Box3();

  constructor(private readonly host: HTMLElement) {
    this.renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    this.renderer.setClearColor(0xf8fafc);
    this.renderer.localClippingEnabled = true;
    this.renderer.domElement.style.display = 'block';
    host.appendChild(this.renderer.domElement);
    this.camera = new THREE.PerspectiveCamera(50, 1, 0.05, 20_000);
    this.camera.position.set(20, 20, 20);
    this.controls = new OrbitControls(this.camera, this.renderer.domElement);
    this.controls.enableDamping = false;
    this.controls.addEventListener('change', () => this.render());
    this.scene.add(new THREE.HemisphereLight(0xffffff, 0x94a3b8, 1.6));
    const sun = new THREE.DirectionalLight(0xffffff, 1.4);
    sun.position.set(50, 100, 30);
    this.scene.add(sun, this.root, this.measureGroup);
    this.ro = new ResizeObserver(() => this.resize());
    this.ro.observe(host);
    this.resize();
  }

  private resize() {
    const w = Math.max(1, this.host.clientWidth), h = Math.max(1, this.host.clientHeight);
    this.renderer.setSize(w, h, false);
    this.renderer.domElement.style.width = '100%';
    this.renderer.domElement.style.height = '100%';
    this.camera.aspect = w / h;
    this.camera.updateProjectionMatrix();
    this.render();
  }

  render() {
    if (this.frame) return;
    this.frame = requestAnimationFrame(() => { this.frame = 0; this.renderer.render(this.scene, this.camera); });
  }

  /** Parses the IFC bytes and builds one group per element (key: GlobalId). */
  async load(bytes: Uint8Array): Promise<LoadResult> {
    const t0 = performance.now();
    await this.api.Init((path: string) => (path.endsWith('.wasm') ? wasmUrl : path), true);
    const id = this.api.OpenModel(bytes, { COORDINATE_TO_ORIGIN: true });
    if (id < 0) throw new Error('Không mở được tệp IFC trong trình duyệt.');
    this.modelId = id;
    this.api.StreamAllMeshes(id, mesh => {
      const guid = this.globalIdOf(mesh.expressID);
      if (!guid) return;
      const group = this.byGuid.get(guid) ?? new THREE.Group();
      group.userData = { globalId: guid, expressId: mesh.expressID };
      const n = mesh.geometries.size();
      for (let i = 0; i < n; i++) {
        const pg = mesh.geometries.get(i);
        if (pg.geomType !== undefined && pg.geomType !== 0) continue; // lines/points: annotations only
        const g = this.api.GetGeometry(id, pg.geometryExpressID);
        const v = this.api.GetVertexArray(g.GetVertexData(), g.GetVertexDataSize());
        const idx = this.api.GetIndexArray(g.GetIndexData(), g.GetIndexDataSize());
        g.delete();
        if (idx.length === 0) continue;
        const pos = new Float32Array(v.length / 2), nor = new Float32Array(v.length / 2);
        for (let k = 0, j = 0; k < v.length; k += 6, j += 3) {
          pos[j] = v[k]; pos[j + 1] = v[k + 1]; pos[j + 2] = v[k + 2];
          nor[j] = v[k + 3]; nor[j + 1] = v[k + 4]; nor[j + 2] = v[k + 5];
        }
        const geo = new THREE.BufferGeometry();
        geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
        geo.setAttribute('normal', new THREE.BufferAttribute(nor, 3));
        geo.setIndex(new THREE.BufferAttribute(idx, 1));
        geo.applyMatrix4(new THREE.Matrix4().fromArray(pg.flatTransformation));
        const c = pg.color;
        const m = new THREE.Mesh(geo, this.material(c.x, c.y, c.z, c.w));
        m.userData = { globalId: guid };
        this.original.set(m, m.material as THREE.Material);
        group.add(m);
      }
      if (group.children.length && !group.parent) { this.byGuid.set(guid, group); this.root.add(group); }
    }, true);
    this.readStoreys(id);
    this.bounds = new THREE.Box3().setFromObject(this.root);
    this.fit();
    return { elements: this.byGuid.size, storeys: this.storeyMembers.size, ms: Math.round(performance.now() - t0) };
  }

  private globalIdOf(expressId: number): string | null {
    const known = this.guidByExpress.get(expressId);
    if (known) return known;
    if (this.modelId === null) return null;
    const line = this.api.GetLine(this.modelId, expressId, false) as { GlobalId?: { value?: string } } | null;
    const g = line?.GlobalId?.value ?? null;
    if (g) this.guidByExpress.set(expressId, g);
    return g;
  }

  /** Storey (express id) → GlobalIds of the elements it contains, from IfcRelContainedInSpatialStructure. */
  private readStoreys(id: number) {
    const rels = this.api.GetLineIDsWithType(id, IFCRELCONTAINEDINSPATIALSTRUCTURE);
    for (let i = 0; i < rels.size(); i++) {
      const rel = this.api.GetLine(id, rels.get(i), false) as { RelatingStructure?: { value: number }; RelatedElements?: { value: number }[] };
      const storey = rel.RelatingStructure?.value;
      if (!storey) continue;
      const list = this.storeyMembers.get(storey) ?? [];
      for (const e of rel.RelatedElements ?? []) { const g = this.globalIdOf(e.value); if (g && this.byGuid.has(g)) list.push(g); }
      this.storeyMembers.set(storey, list);
    }
  }

  private material(r: number, g: number, b: number, a: number): THREE.Material {
    const key = `${r.toFixed(3)}|${g.toFixed(3)}|${b.toFixed(3)}|${a.toFixed(2)}`;
    let m = this.colorCache.get(key);
    if (!m) {
      m = new THREE.MeshLambertMaterial({ color: new THREE.Color(r, g, b), transparent: a < 1, opacity: a, side: THREE.DoubleSide, depthWrite: a >= 1 });
      this.colorCache.set(key, m);
    }
    return m;
  }

  private paint(guid: string) {
    const group = this.byGuid.get(guid);
    if (!group) return;
    const sel = this.selected.has(guid);
    const color = sel ? null : this.colors?.get(guid);
    group.traverse(o => {
      if (!(o instanceof THREE.Mesh)) return;
      let m: THREE.Material;
      if (sel) m = highlight;
      else if (color) {
        const c = new THREE.Color(color);
        m = this.material(c.r, c.g, c.b, 1);
      } else m = this.original.get(o) ?? (o.material as THREE.Material);
      o.material = this.xray && !sel ? this.ghost(m) : m;
    });
  }

  private ghost(m: THREE.Material): THREE.Material {
    let g = this.ghostCache.get(m);
    if (!g) {
      g = m.clone();
      g.transparent = true;
      g.opacity = 0.12;
      g.depthWrite = false;
      this.ghostCache.set(m, g);
    }
    return g;
  }

  /** Turns x-ray on or off (on while a selection is focused; off when the whole model is shown again). */
  setXray(on: boolean) {
    if (this.xray === on) return;
    this.xray = on;
    for (const g of this.byGuid.keys()) this.paint(g);
    this.render();
  }
  get xrayOn() { return this.xray; }

  get elementIds(): string[] { return [...this.byGuid.keys()]; }
  has(guid: string) { return this.byGuid.has(guid); }
  storeyElements(storeyExpressId: number): string[] { return this.storeyMembers.get(storeyExpressId) ?? []; }

  /** Highlights the selected elements (several with Ctrl/Shift-click or from a search). */
  select(guids: string[]) {
    const prev = this.selected;
    this.selected = new Set(guids.filter(g => this.byGuid.has(g)));
    for (const g of prev) this.paint(g);
    for (const g of this.selected) this.paint(g);
    this.render();
  }

  /** Colours by business status (4D, link status); null restores the model colours. */
  setColors(colors: Map<string, string> | null) {
    this.colors = colors;
    for (const g of this.byGuid.keys()) this.paint(g);
    this.render();
  }

  setHidden(guids: Iterable<string>, hidden: boolean) {
    for (const g of guids) { const o = this.byGuid.get(g); if (o) o.visible = !hidden; }
    this.render();
  }
  /** Shows only these elements (null shows everything). */
  isolate(guids: string[] | null) {
    const keep = guids ? new Set(guids) : null;
    for (const [g, o] of this.byGuid) o.visible = keep ? keep.has(g) : true;
    this.render();
  }
  hiddenIds(): string[] { return [...this.byGuid].filter(([, o]) => !o.visible).map(([g]) => g); }

  /** Horizontal section: everything above <paramref name="height"/> (model metres) is cut away; null removes the cut. */
  setSection(height: number | null) {
    this.sectionPlane = height === null ? null : new THREE.Plane(new THREE.Vector3(0, -1, 0), height);
    this.renderer.clippingPlanes = this.sectionPlane ? [this.sectionPlane] : [];
    this.render();
  }

  fit(guids?: string[]) {
    const box = new THREE.Box3();
    if (guids?.length) for (const g of guids) { const o = this.byGuid.get(g); if (o) box.expandByObject(o); }
    else box.setFromObject(this.root);
    if (box.isEmpty()) return;
    const size = box.getSize(new THREE.Vector3()).length() || 1;
    const center = box.getCenter(new THREE.Vector3());
    const dir = new THREE.Vector3(1, 0.8, 1).normalize();
    // focusing on a few elements: look through the rest (x-ray) and keep the camera outside the model, never inside a wall
    const focus = !!guids?.length;
    const modelSize = this.bounds.isEmpty() ? size : this.bounds.getSize(new THREE.Vector3()).length();
    let dist = size * 1.2;
    if (focus) {
      const probe = center.clone();
      while (dist < modelSize * 3 && this.bounds.containsPoint(probe.copy(center).addScaledVector(dir, dist))) dist *= 1.25;
      dist *= 1.3; // a little context around the element
    }
    this.setXray(focus);
    this.camera.position.copy(center).addScaledVector(dir, dist);
    this.camera.near = Math.max(0.01, Math.min(size, modelSize) / 1000);
    this.camera.far = Math.max(size, modelSize) * 100;
    this.camera.updateProjectionMatrix();
    this.controls.target.copy(center);
    this.controls.update();
    this.render();
  }

  /** Orbit / zoom by buttons (keyboard and touch users). */
  orbit(deg: number) {
    const off = this.camera.position.clone().sub(this.controls.target);
    off.applyAxisAngle(new THREE.Vector3(0, 1, 0), THREE.MathUtils.degToRad(deg));
    this.camera.position.copy(this.controls.target).add(off);
    this.controls.update();
  }
  zoom(factor: number) {
    const off = this.camera.position.clone().sub(this.controls.target).multiplyScalar(factor);
    this.camera.position.copy(this.controls.target).add(off);
    this.controls.update();
  }

  pick(clientX: number, clientY: number): PickResult | null {
    const rect = this.renderer.domElement.getBoundingClientRect();
    const ndc = new THREE.Vector2(((clientX - rect.left) / rect.width) * 2 - 1, -((clientY - rect.top) / rect.height) * 2 + 1);
    const ray = new THREE.Raycaster();
    ray.setFromCamera(ndc, this.camera);
    const hits = ray.intersectObjects(this.root.children, true).filter(h => {
      let o: THREE.Object3D | null = h.object;
      while (o) { if (!o.visible) return false; o = o.parent; }
      return !this.sectionPlane || this.sectionPlane.distanceToPoint(h.point) >= 0;
    });
    const hit = hits[0];
    if (!hit) return null;
    const guid = hit.object.userData.globalId as string;
    const expressId = (this.byGuid.get(guid)?.userData.expressId as number) ?? 0;
    return { globalId: guid, expressId, point: [hit.point.x, hit.point.y, hit.point.z] };
  }

  drawMeasure(a: [number, number, number] | null, b: [number, number, number] | null) {
    this.measureGroup.clear();
    const pts = [a, b].filter((p): p is [number, number, number] => !!p).map(p => new THREE.Vector3(...p));
    const dotGeo = new THREE.SphereGeometry(Math.max(0.03, this.bounds.getSize(new THREE.Vector3()).length() / 400), 12, 12);
    for (const p of pts) { const s = new THREE.Mesh(dotGeo, new THREE.MeshBasicMaterial({ color: 0xbe123c, depthTest: false })); s.position.copy(p); s.renderOrder = 10; this.measureGroup.add(s); }
    if (pts.length === 2) {
      const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints(pts), new THREE.LineBasicMaterial({ color: 0xbe123c, depthTest: false }));
      line.renderOrder = 10;
      this.measureGroup.add(line);
    }
    this.render();
  }

  cameraState(): CameraState {
    const p = this.camera.position, t = this.controls.target;
    return { position: [p.x, p.y, p.z], target: [t.x, t.y, t.z] };
  }
  setCamera(c: CameraState) {
    this.camera.position.set(...c.position);
    this.controls.target.set(...c.target);
    this.controls.update();
  }

  screenshot(): string {
    this.renderer.render(this.scene, this.camera);
    return this.renderer.domElement.toDataURL('image/png');
  }

  dispose() {
    cancelAnimationFrame(this.frame);
    this.ro.disconnect();
    this.controls.dispose();
    this.root.traverse(o => { if (o instanceof THREE.Mesh) o.geometry.dispose(); });
    for (const m of this.colorCache.values()) m.dispose();
    for (const m of this.ghostCache.values()) m.dispose();
    this.renderer.dispose();
    this.renderer.domElement.remove();
    if (this.modelId !== null) { try { this.api.CloseModel(this.modelId); } catch { /* already closed */ } }
  }
}
