// The 3D view in the workshop. Draws a design, lets parts be picked and dragged,
// and writes STL files. It decides nothing about a design: which copies exist,
// where they are and what cuts what all arrive worked out (see DesignScene.cs),
// and a drag is reported back rather than kept.
//
// Millimetres, z up, as everywhere else.

import * as T from '../lib/modelling/three.bundle.js';
import { fused, ready, solidsOf, trianglesOf } from './ada-solids.js';

const CREASE = 0.6;                 // Sharper than this, in radians, is an edge.
const REVEAL_MS = 550;
const REVEAL_STAGGER_MS = 70;
const FROM = {
  front: [0, -1, 0.12],
  back: [0, 1, 0.12],
  left: [-1, 0, 0.12],
  right: [1, 0, 0.12],
  // Exactly overhead leaves "up" undefined, so very slightly off it.
  top: [0, -0.001, 1],
  bottom: [0, -0.001, -1],
  corner: [0.75, -1, 0.62],
};

export async function create(host, dotnet) {
  await ready();
  return new Stage(host, dotnet);
}

class Stage {
  constructor(host, dotnet) {
    this.host = host;
    this.dotnet = dotnet;
    this.still = matchMedia('(prefers-reduced-motion: reduce)').matches;
    this.solids = new Map();        // Part name to { key, meshes }.
    this.parts = new Map();
    this.explode = { now: 0, goal: 0 };
    this.glass = false;
    this.mode = 'move';
    this.selected = null;
    this.flight = null;

    // Throws where there is no WebGL, which the page reports.
    this.renderer = new T.WebGLRenderer({ antialias: true, alpha: true });
    this.renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
    host.prepend(this.renderer.domElement);

    this.caption = document.createElement('p');
    this.caption.className = 'stage-scale';
    host.append(this.caption);

    this.scene = new T.Scene();
    this.scene.add(new T.HemisphereLight(0xdff3ff, 0x0b1620, 1.7));
    this.lamp = new T.DirectionalLight(0xffffff, 2.2);
    this.scene.add(this.lamp, this.lamp.target);

    this.camera = new T.PerspectiveCamera(38, 1, 1, 10000);
    this.camera.up.set(0, 0, 1);
    this.camera.position.set(150, -200, 125);

    this.orbit = new T.OrbitControls(this.camera, this.renderer.domElement);
    this.orbit.enableDamping = !this.still;
    this.orbit.addEventListener('change', () => this.draw());
    this.orbit.addEventListener('start', () => { this.flight = null; });

    this.pivot = new T.Object3D();
    this.scene.add(this.pivot);
    this.gizmo = new T.TransformControls(this.camera, this.renderer.domElement);
    this.gizmo.setSpace('local');
    this.gizmo.setSize(0.85);
    this.gizmo.addEventListener('change', () => this.draw());
    this.gizmo.addEventListener('objectChange', () => this.dragged());
    this.gizmo.addEventListener('dragging-changed', e => this.dragging(e.value));
    this.scene.add(this.gizmo.getHelper());

    this.listenForPicks();
    this.observer = new ResizeObserver(() => this.resize());
    this.observer.observe(host);
    this.resize();
    this.setGround(100);
    this.fly(FROM.corner, true);
  }

  // ---- What the page asks for ----

  /** Shows a design, rebuilding only what differs from what is on screen. */
  show(scene) {
    const fresh = scene.id !== this.id;

    if (fresh) {
      this.id = scene.id;
      this.selected = null;
      this.explode = { now: 0, goal: 0 };
      this.clear();
    }

    this.parts = new Map(scene.parts.map(p => [p.name, p]));
    const wanted = new Map();

    for (const part of scene.parts) {
      const holes = part.holes.map(name => this.parts.get(name));
      // A hole is built only while selected, to show where it goes.
      if (part.isHole && part.name !== this.selected) {
        continue;
      }
      wanted.set(part.name, { part, holes, key: JSON.stringify([part, holes]) });
    }

    for (const [name, solid] of this.solids) {
      if (wanted.get(name)?.key !== solid.key) {
        this.discard(name);
      }
    }

    const known = this.known ?? new Set();
    const arriving = [...wanted.keys()].filter(name => !known.has(name)).length;
    const stagger = Math.min(REVEAL_STAGGER_MS, 1500 / arriving);
    let order = 0;

    for (const [name, { part, holes, key }] of wanted) {
      if (!this.solids.has(name)) {
        this.build(part, holes, key, known.has(name) ? null : stagger * order++);
      }
    }

    this.known = new Set(scene.parts.map(p => p.name));
    this.arrange();
    this.settle(fresh);
    this.attach();
    this.draw();
  }

  look(view) {
    if (view.explode != null) {
      this.explode.goal = view.explode / 100;
      this.fly(null);
    }
    if (view.seeThrough != null) {
      this.glass = view.seeThrough;
      this.eachMesh((mesh, part) => this.finish(mesh, part));
    }
    if (view.turning != null) {
      this.orbit.autoRotate = view.turning;
      this.orbit.autoRotateSpeed = 2.4;
    }
    if (FROM[view.from]) {
      this.fly(FROM[view.from]);
    }
    this.attach();
    this.draw();
  }

  select(name) {
    if (this.selected === name) {
      return;
    }

    const before = this.selected;
    this.selected = name;

    if (this.parts.get(before)?.isHole) {
      this.discard(before);
    }

    const part = this.parts.get(name);
    if (part?.isHole && !this.solids.has(name)) {
      this.build(part, [], '', 0);
      this.arrange();
    }

    this.eachMesh((mesh, p) => this.finish(mesh, p));
    this.attach();
    this.draw();
  }

  /** "move", "turn", "resize" or "look", which only looks. */
  use(mode) {
    this.mode = mode;
    this.attach();
    this.draw();
  }

  /** The solids as a binary STL, for a slicer. */
  stl() {
    const solids = [...this.solids]
      .filter(([name]) => !this.parts.get(name).isHole)
      .flatMap(([, { meshes }]) => meshes.map(m => m.userData.solid));

    const whole = fused(solids);
    const a = trianglesOf(whole);
    whole.delete();

    const view = new DataView(new ArrayBuffer(84 + a.length / 9 * 50));
    view.setUint32(80, a.length / 9, true);

    for (let i = 0, at = 84; i < a.length; i += 9, at += 50) {
      const values = [...normalOf(a, i).toArray(), ...a.subarray(i, i + 9)];
      values.forEach((v, j) => view.setFloat32(at + j * 4, v, true));
    }

    return new Blob([view.buffer], { type: 'model/stl' });
  }

  stlStream() {
    return DotNet.createJSStreamReference(this.stl());
  }

  download(fileName) {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(this.stl());
    link.download = fileName;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
  }

  dispose() {
    this.gone = true;
    cancelAnimationFrame(this.frame);
    this.observer.disconnect();
    this.gizmo.detach();
    this.gizmo.dispose();
    this.orbit.dispose();
    this.clear();
    this.renderer.dispose();
    // Browsers allow only a handful at once and free them late.
    this.renderer.forceContextLoss();
    this.renderer.domElement.remove();
    this.caption.remove();
  }

  // ---- Building ----

  /** @param delay Milliseconds before it fades in, or null for a part already on screen, which only glows. */
  build(part, holes, key, delay) {
    let solids;

    try {
      solids = solidsOf(part, holes);
    } catch (error) {
      // One impossible outline should not take the rest of the model with it.
      console.warn(`ADA workshop: could not build ${part.name}.`, error);
      solids = [];
    }

    // A hole can swallow a copy whole.
    const meshes = solids.filter(solid => !solid.isEmpty() || solid.delete()).map(solid => {
      const geometry = smooth(trianglesOf(solid));
      const mesh = new T.Mesh(geometry, new T.MeshStandardMaterial({ roughness: 0.5, metalness: 0.15 }));
      const edges = new T.EdgesGeometry(geometry, CREASE * 180 / Math.PI);
      mesh.add(new T.LineSegments(edges, new T.LineBasicMaterial({ transparent: true })));
      mesh.userData = { name: part.name, solid, centre: geometry.boundingBox.getCenter(new T.Vector3()) };

      if (!this.still) {
        mesh.userData.reveal = performance.now() + (delay ?? 0);
        mesh.userData.fadesIn = delay !== null;
      }

      this.finish(mesh, part);
      this.scene.add(mesh);
      return mesh;
    });

    this.solids.set(part.name, { key, meshes });
  }

  /** Colours a mesh for what it is and whether it is picked out. */
  finish(mesh, part) {
    const picked = part.name === this.selected;
    const clear = this.glass || part.seeThrough || part.isHole;
    const opacity = part.isHole ? 0.18 : clear ? 0.3 : 1;
    const age = mesh.userData.reveal == null ? 1 : reveal(mesh.userData.reveal);
    const shown = mesh.userData.fadesIn ? age : 1;
    const glow = mesh.userData.fadesIn ? 0.9 : 0.35;
    const colour = new T.Color(part.colour);

    mesh.material.color.copy(colour);
    mesh.material.emissive.copy(colour);
    mesh.material.emissiveIntensity = (picked ? 0.3 : 0.05) + glow * (1 - age);
    mesh.material.opacity = opacity * shown;
    mesh.material.transparent = mesh.material.opacity < 1;
    mesh.material.depthWrite = !mesh.material.transparent;

    const lines = mesh.children[0].material;
    lines.color.copy(picked || part.isHole ? new T.Color(0xffffff) : colour.clone().lerp(new T.Color(0xffffff), 0.45));
    // Edges come first, then the body fills in between them.
    lines.opacity = Math.min(1, shown * 3) * (picked ? 1 : clear ? 0.8 : 0.5);
  }

  discard(name) {
    for (const mesh of this.solids.get(name)?.meshes ?? []) {
      this.scene.remove(mesh);
      mesh.userData.solid.delete();
      mesh.geometry.dispose();
      mesh.material.dispose();
      mesh.children[0].geometry.dispose();
      mesh.children[0].material.dispose();
    }
    this.solids.delete(name);
  }

  clear() {
    this.gizmo.detach();
    for (const name of [...this.solids.keys()]) {
      this.discard(name);
    }
    this.known = null;
  }

  eachMesh(action) {
    for (const [name, solid] of this.solids) {
      for (const mesh of solid.meshes) {
        action(mesh, this.parts.get(name));
      }
    }
  }

  // ---- Arrangement and camera ----

  bounds() {
    const box = new T.Box3();
    this.eachMesh((mesh, part) => {
      if (!part.isHole) {
        box.union(mesh.geometry.boundingBox);
      }
    });
    return box;
  }

  /** Works out which way each solid goes when the design is pulled apart. */
  arrange() {
    const box = this.bounds();
    const middle = box.isEmpty() ? new T.Vector3() : box.getCenter(new T.Vector3());
    const reach = box.isEmpty() ? 1 : box.getSize(new T.Vector3()).length();
    let stack = 0;

    this.eachMesh(mesh => {
      const away = mesh.userData.centre.clone().sub(middle);
      // Things sharing a centre would otherwise stay inside one another.
      if (away.length() < reach * 0.02) {
        away.set(0, 0, reach * 0.18 * stack++);
      }
      mesh.userData.away = away.multiplyScalar(1.3);
    });
    this.pull();
  }

  pull() {
    this.eachMesh(mesh => {
      mesh.matrixAutoUpdate = true;
      mesh.position.copy(mesh.userData.away).multiplyScalar(this.explode.now);
      mesh.quaternion.identity();
      mesh.scale.setScalar(1);
    });
  }

  /** Reframes for a new design, or one that has outgrown or shrunk within the view. */
  settle(fresh) {
    const box = this.bounds();
    if (box.isEmpty()) {
      return;
    }

    const ball = box.getBoundingSphere(new T.Sphere());
    const change = this.framed ? ball.radius / this.framed.radius : 0;
    const drift = this.framed ? ball.center.distanceTo(this.framed.center) / this.framed.radius : 0;

    if (fresh || !this.framed || change > 1.1 || change < 0.6 || drift > 0.35) {
      this.framed = ball;
      this.setGround(ball.radius);
      this.fly(fresh ? FROM.corner : null, fresh);
    }
  }

  /** Moves the camera to see everything, from a direction or from where it is. */
  fly(from, atOnce = false) {
    const ball = this.framed ?? new T.Sphere(new T.Vector3(0, 0, 20), 100);
    const direction = from
      ? new T.Vector3(...from).normalize()
      : this.camera.position.clone().sub(this.orbit.target).normalize();

    const half = this.camera.fov * Math.PI / 360;
    const narrow = Math.min(half, Math.atan(Math.tan(half) * this.camera.aspect));
    const distance = 1.12 * ball.radius / Math.sin(narrow) * (1 + 1.3 * this.explode.goal);

    this.camera.near = distance / 200;
    this.camera.far = distance * 40;
    this.camera.updateProjectionMatrix();

    const flight = {
      start: performance.now(),
      eye: this.camera.position.clone(),
      target: this.orbit.target.clone(),
      toEye: ball.center.clone().addScaledVector(direction, distance),
      toTarget: ball.center.clone(),
    };

    if (atOnce || this.still) {
      this.camera.position.copy(flight.toEye);
      this.orbit.target.copy(flight.toTarget);
      this.orbit.update();
    } else {
      this.flight = flight;
    }
    this.draw();
  }

  setGround(radius) {
    const power = 10 ** Math.floor(Math.log10(radius / 5));
    const step = [1, 2, 5, 10].find(n => n * power >= radius / 5) * power;
    const across = step * Math.ceil(radius * 5 / step) * 2;

    if (this.grid) {
      this.scene.remove(this.grid);
      this.grid.geometry.dispose();
      this.grid.material.dispose();
    }

    this.grid = new T.GridHelper(across, across / step, 0x4d8ba6, 0x1d3d4e);
    this.grid.rotation.x = Math.PI / 2;
    // Just under the ground, or it shimmers through the bottom of things.
    this.grid.position.z = -radius * 0.002;
    this.grid.material.transparent = true;
    this.grid.material.opacity = 0.55;
    this.scene.add(this.grid);
    this.scene.fog = new T.Fog(0x071019, radius * 4, radius * 13);

    this.caption.textContent = `Grid ${step >= 1000 ? `${step / 1000} m` : `${Number(step.toPrecision(1))} mm`}`;

    const snap = Math.max(0.1, power / 10);
    this.gizmo.setTranslationSnap(snap);
    this.gizmo.setRotationSnap(5 * Math.PI / 180);
  }

  // ---- Picking and dragging ----

  listenForPicks() {
    const canvas = this.renderer.domElement;
    let from = null;

    canvas.addEventListener('pointerdown', e => {
      from = this.gizmo.axis ? null : [e.clientX, e.clientY];
    });
    canvas.addEventListener('pointerup', e => {
      if (from && Math.hypot(e.clientX - from[0], e.clientY - from[1]) < 6) {
        this.pick(e);
      }
      from = null;
    });
  }

  pick(e) {
    const area = this.renderer.domElement.getBoundingClientRect();
    const ray = new T.Raycaster();
    ray.setFromCamera(new T.Vector2(
      (e.clientX - area.left) / area.width * 2 - 1,
      1 - (e.clientY - area.top) / area.height * 2), this.camera);

    const meshes = [...this.solids.values()].flatMap(s => s.meshes);
    const name = ray.intersectObjects(meshes, false)[0]?.object.userData.name ?? null;

    if (name !== this.selected) {
      this.select(name);
      this.tell('Picked', name);
    }
  }

  /** Puts the handles on the selected part, where dragging it would make sense. */
  attach() {
    const part = this.parts.get(this.selected);
    const mode = { move: 'translate', turn: 'rotate', resize: 'scale' }[this.mode];

    if (!part || !mode || this.explode.goal > 0) {
      this.gizmo.detach();
      return;
    }
    if (this.gizmo.dragging) {
      return;
    }

    this.home = new T.Matrix4().fromArray(part.placements[0]);
    // About x, then y, then z: the order PartGeometry turns things in.
    this.pivot.rotation.order = 'ZYX';
    this.home.decompose(this.pivot.position, this.pivot.quaternion, this.pivot.scale);
    this.gizmo.setMode(mode);
    // Handles along the model's own axes when moving, the part's when turning.
    this.gizmo.setSpace(mode === 'translate' ? 'world' : 'local');
    this.gizmo.attach(this.pivot);
  }

  dragging(started) {
    this.orbit.enabled = !started;

    if (started || !this.selected) {
      return;
    }

    const { position, rotation, scale } = this.pivot;

    if (this.mode === 'resize') {
      this.tell('Resized', this.selected, scale.toArray());
    } else {
      this.tell('Placed', this.selected, position.toArray(), rotation.toArray().slice(0, 3).map(r => r * 180 / Math.PI));
    }
  }

  /** Follows the hand with the first copy. The others, and any holes, catch up on release. */
  dragged() {
    const mesh = this.solids.get(this.selected)?.meshes[0];

    if (mesh && this.gizmo.dragging) {
      this.pivot.updateMatrix();
      mesh.matrixAutoUpdate = false;
      mesh.matrix.copy(this.pivot.matrix).multiply(this.home.clone().invert());
    }
  }

  tell(method, ...values) {
    this.dotnet.invokeMethodAsync(method, ...values).catch(error => {
      if (!this.gone) {
        console.warn('ADA workshop:', error);
      }
    });
  }

  // ---- Drawing ----

  resize() {
    const { clientWidth: width, clientHeight: height } = this.host;
    if (width && height) {
      const before = this.camera.aspect;
      this.renderer.setSize(width, height);
      this.camera.aspect = width / height;
      this.camera.updateProjectionMatrix();
      if (this.framed && Math.abs(before - this.camera.aspect) > 0.2) {
        this.fly(null, true);
      }
      this.draw();
    }
  }

  /** Asks for a frame. Nothing is drawn while nothing changes, to spare a phone's battery. */
  draw() {
    this.frame ??= requestAnimationFrame(() => {
      this.frame = null;
      if (!this.gone) {
        this.step(performance.now());
      }
    });
  }

  step(now) {
    let moving = this.orbit.autoRotate;

    if (this.flight) {
      const f = this.flight;
      const t = Math.min(1, (now - f.start) / 700);
      const ease = 1 - (1 - t) ** 3;
      // Round the target rather than straight through it.
      const from = f.eye.clone().sub(f.target);
      const to = f.toEye.clone().sub(f.toTarget);
      const reach = from.length() + (to.length() - from.length()) * ease;
      const way = from.normalize().lerp(to.normalize(), ease);
      if (way.length() < 0.01) {
        way.set(1, 0, 0.1);
      }
      this.orbit.target.lerpVectors(f.target, f.toTarget, ease);
      this.camera.position.copy(this.orbit.target).addScaledVector(way.normalize(), reach);
      if (t === 1) {
        this.flight = null;
      }
      moving = true;
    }

    if (this.explode.now !== this.explode.goal) {
      const left = this.explode.goal - this.explode.now;
      this.explode.now = this.still || Math.abs(left) < 0.004 ? this.explode.goal : this.explode.now + left * 0.14;
      this.pull();
      moving = true;
    }

    this.eachMesh((mesh, part) => {
      if (mesh.userData.reveal != null) {
        if (reveal(mesh.userData.reveal) === 1) {
          mesh.userData.reveal = null;
        }
        this.finish(mesh, part);
        moving = true;
      }
    });

    this.orbit.update();
    this.lamp.position.copy(this.camera.position).add(new T.Vector3(0, 0, this.framed?.radius ?? 50));
    this.lamp.target.position.copy(this.orbit.target);
    this.renderer.render(this.scene, this.camera);

    if (moving) {
      this.draw();
    }
  }
}

function reveal(start) {
  return Math.min(1, Math.max(0, (performance.now() - start) / REVEAL_MS));
}

function smooth(triangles) {
  const flat = new T.BufferGeometry();
  flat.setAttribute('position', new T.BufferAttribute(triangles, 3));
  const geometry = T.toCreasedNormals(flat, CREASE);
  geometry.computeBoundingBox();
  return geometry;
}

function normalOf(array, i) {
  const a = new T.Vector3().fromArray(array, i);
  const b = new T.Vector3().fromArray(array, i + 3).sub(a);
  const c = new T.Vector3().fromArray(array, i + 6).sub(a);
  return b.cross(c).normalize();
}
