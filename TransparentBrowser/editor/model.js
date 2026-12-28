// 3D-bestanden bekijken: stl, 3mf, obj, ply, glb en gcode.
import { $, source, info, fail, sizeText } from './fw3.js';
import { THREE, OrbitControls, STLLoader, OBJLoader, PLYLoader, ThreeMFLoader, GCodeLoader, GLTFLoader } from './three/three.js';
try {
  const { name, size } = await info(), kind = name.split('.').pop().toLowerCase(), box = $('vak');
  document.title = $('naam').textContent = $('naam').title = name;
  if (size > 400e6) throw new Error('This model is too large to show here.');
  const data = await (await fetch(source)).arrayBuffer(), text = () => new TextDecoder().decode(data);
  const plain = () => new THREE.MeshStandardMaterial({ color: 0x35c3d6, roughness: .55, metalness: .1, side: THREE.DoubleSide });
  const mesh = shape => { shape.deleteAttribute('normal'); shape.computeVertexNormals(); const m = plain(); if (shape.attributes.color) { m.vertexColors = true; m.color.set(0xffffff); } return new THREE.Mesh(shape, m); };
  let model;
  try {
    if (kind === 'stl') model = mesh(new STLLoader().parse(data));
    else if (kind === 'ply') model = mesh(new PLYLoader().parse(data));
    else if (kind === 'obj') { model = new OBJLoader().parse(text()); model.traverse(o => { if (o.isMesh) o.material = plain(); }); }
    else if (kind === '3mf') model = new ThreeMFLoader().parse(data);
    else if (kind === 'gcode') model = new GCodeLoader().parse(text());
    else if (kind === 'glb') model = (await new GLTFLoader().parseAsync(data, '')).scene;
  } catch { }
  if (!model) throw new Error('This 3D file cannot be read.');
  const scene = new THREE.Scene(), pivot = new THREE.Group(); pivot.add(model); scene.add(pivot);
  if (kind === 'gcode') model.rotation.set(0, 0, 0);
  if (kind !== 'glb') pivot.rotation.x = -Math.PI / 2; // Printers rekenen met Z omhoog.
  pivot.updateMatrixWorld(true);
  const area = new THREE.Box3().setFromObject(model), whole = area.getSize(new THREE.Vector3()), middle = area.getCenter(new THREE.Vector3());
  if (area.isEmpty() || !Number.isFinite(whole.length())) throw new Error('This 3D file is empty.');
  let triangles = 0; model.traverse(o => { if (o.isMesh) triangles += (o.geometry.index?.count ?? o.geometry.attributes.position.count) / 3 * (o.count ?? 1); });
  const unit = kind === 'glb' ? 'm' : 'mm', round = v => v.toFixed(v < 10 ? 2 : 1);
  $('maten').textContent = `${round(whole.x)} × ${round(whole.z)} × ${round(whole.y)} ${unit}${triangles ? `, ${Math.round(triangles).toLocaleString('en')} triangles` : ''}`;

  const renderer = new THREE.WebGLRenderer({ antialias: true }), far = whole.length();
  renderer.setPixelRatio(Math.min(2, devicePixelRatio)); renderer.setClearColor(0x12171b); box.append(renderer.domElement);
  const camera = new THREE.PerspectiveCamera(40, 1, far / 1000, far * 20), control = new OrbitControls(camera, renderer.domElement);
  scene.add(new THREE.HemisphereLight(0xffffff, 0x445566, 1.6)); const lamp = new THREE.DirectionalLight(0xffffff, 2); camera.add(lamp); lamp.position.set(1, 1, 1); scene.add(camera);
  const grid = new THREE.GridHelper(Math.max(whole.x, whole.z) * 2, 20, 0x4a5a64, 0x2c343a); grid.position.set(middle.x, area.min.y, middle.z); scene.add(grid);
  const draw = () => renderer.render(scene, camera);
  const home = () => { camera.position.copy(middle).add(new THREE.Vector3(.9, .75, 1.2).normalize().multiplyScalar(far * 1.55)); control.target.copy(middle); control.update(); draw(); };
  const fit = () => { renderer.setSize(box.clientWidth, box.clientHeight); camera.aspect = box.clientWidth / Math.max(1, box.clientHeight); camera.updateProjectionMatrix(); draw(); };
  const cut = new THREE.Plane(new THREE.Vector3(0, -1, 0), area.max.y + 1);
  const all = act => model.traverse(o => { if (o.material) for (const m of [o.material].flat()) act(m); });
  $('snede').oninput = () => { const part = $('snede').value / 1000; cut.constant = part === 1 ? area.max.y + far : area.min.y + whole.y * part; renderer.localClippingEnabled = part < 1; all(m => { m.clippingPlanes = [cut]; }); draw(); };
  $('draad').onclick = () => { const on = $('draad').getAttribute('aria-pressed') !== 'true'; $('draad').setAttribute('aria-pressed', on); all(m => { m.wireframe = on; }); draw(); };
  $('draai').onclick = () => { control.autoRotate = !control.autoRotate; $('draai').setAttribute('aria-pressed', control.autoRotate); if (control.autoRotate) requestAnimationFrame(turn); };
  function turn() { if (!control.autoRotate) return; control.update(); draw(); requestAnimationFrame(turn); }
  $('recht').onclick = home; control.addEventListener('change', draw); addEventListener('resize', fit); fit(); home(); window.klaar = true;
} catch (error) { fail(error); }
