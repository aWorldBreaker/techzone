import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';

export function mountPcScene(builder, selectSlot) {
    const find = selector => builder.querySelector(selector);
    const viewport = find('[data-pc-viewport]');
    const host = find('[data-pc-canvas]');
    const fallback = find('[data-pc-fallback]');
    const controlsBar = find('[data-pc-controls]');
    const meter = find('[data-pc-meter]');
    const focusClash = find('[data-pc-focus-clash]');
    const lidButton = find('[data-pc-lid]');
    const renderer = new THREE.WebGLRenderer({ alpha: true, antialias: true });
    renderer.setPixelRatio(Math.min(devicePixelRatio, 1.65));
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.05;
    renderer.domElement.setAttribute('aria-label', 'Mô hình 3D cấu hình PC');
    renderer.domElement.tabIndex = 0;
    host.append(renderer.domElement);

    const scene = new THREE.Scene();
    const room = new RoomEnvironment();
    const reflections = new THREE.PMREMGenerator(renderer);
    scene.environment = reflections.fromScene(room, .05).texture;
    scene.environmentIntensity = .56;
    room.dispose();
    reflections.dispose();
    const group = new THREE.Group();
    scene.add(group);
    const camera = new THREE.PerspectiveCamera(36, 1, .01, 15);
    const controls = new OrbitControls(camera, renderer.domElement);
    controls.enablePan = false;
    controls.minDistance = .32;
    controls.maxDistance = 2.5;
    controls.minPolarAngle = .2;
    controls.maxPolarAngle = 1.9;
    const lights = [new THREE.HemisphereLight(0xdcebee, 0x445854, .75)];
    for (const [position, intensity, color] of [[[.28, .8, .62], 2.5, 0xf6eee2], [[-.7, .48, -.6], 2.9, 0xc3f5e8], [[-.15, .28, .8], 1.25, 0xcbe2ed]]) {
        const light = new THREE.DirectionalLight(color, intensity);
        light.position.fromArray(position);
        lights.push(light);
    }
    scene.add(...lights);
    const ground = new THREE.GridHelper(1.55, 31, 0x566d67, 0x41534e);
    ground.position.y = -.002;
    ground.material.transparent = true;
    ground.material.opacity = .62;
    scene.add(ground);

    const loader = new GLTFLoader();
    const models = new Map();
    const installed = new Map();
    const raycaster = new THREE.Raycaster();
    const pointer = new THREE.Vector2();
    const metres = number => number / 1000;
    let generation = 0;
    let signature;
    let chassis;
    let lid;
    let lidOpen = true;
    let highlightBox;
    let overlay;
    let marker;
    let markedPoint;
    let collisionPoint;
    let defaultTarget;
    let start;
    let collisionView = false;

    function draw() {
        if (!host.hidden) renderer.render(scene, camera);
        if (markedPoint && !host.hidden && lidOpen) {
            const width = viewport.clientWidth;
            const height = viewport.clientHeight;
            const point = markedPoint.clone().project(camera);
            meter.hidden = point.z < -1 || point.z > 1 || Math.abs(point.x) > 1 || Math.abs(point.y) > 1;
            if (!meter.hidden) {
                const x = Math.min(width - meter.offsetWidth - 5, Math.max(5, (point.x * .5 + .5) * width - meter.offsetWidth / 2));
                const y = Math.min(height - meter.offsetHeight - 5, Math.max(5, (.5 - point.y * .5) * height - meter.offsetHeight - 4));
                meter.style.transform = `translate(${Math.round(x)}px, ${Math.round(y)}px)`;
            }
        } else meter.hidden = true;
    }

    const resize = () => {
        const width = viewport.clientWidth;
        const height = viewport.clientHeight;
        if (!width || !height) return;
        const wasNarrow = camera.aspect < .95;
        camera.aspect = width / height;
        camera.updateProjectionMatrix();
        renderer.setSize(width, height, false);
        if (wasNarrow !== (camera.aspect < .95) && !collisionView) reset();
        draw();
    };
    const observer = new ResizeObserver(resize);
    observer.observe(viewport);
    controls.addEventListener('change', draw);

    function reset() {
        if (!defaultTarget) return;
        collisionView = false;
        controls.target.copy(defaultTarget);
        const distance = camera.aspect < .95 ? 1.17 : .94;
        camera.position.set(.29, defaultTarget.y + .054, distance);
        controls.update();
        draw();
    }

    function toggleLid(open) {
        lidOpen = open;
        if (lid) lid.visible = !lidOpen;
        if (overlay) overlay.visible = lidOpen;
        lidButton.textContent = lidOpen ? 'Đóng nắp' : 'Mở nắp';
        lidButton.setAttribute('aria-pressed', String(lidOpen));
        draw();
    }

    lidButton.addEventListener('click', () => toggleLid(!lidOpen));
    find('[data-pc-reset]').addEventListener('click', reset);
    function zoom(factor) {
        const offset = camera.position.clone().sub(controls.target);
        offset.setLength(THREE.MathUtils.clamp(offset.length() * factor, controls.minDistance, controls.maxDistance));
        camera.position.copy(controls.target).add(offset);
        controls.update();
    }
    find('[data-pc-zoom-in]').addEventListener('click', () => zoom(.86));
    find('[data-pc-zoom-out]').addEventListener('click', () => zoom(1.16));
    focusClash.addEventListener('click', () => {
        if (!collisionPoint) return;
        collisionView = true;
        toggleLid(true);
        controls.target.copy(collisionPoint);
        camera.position.copy(collisionPoint).add(new THREE.Vector3(.055, .075, .28));
        controls.update();
        selectSlot('gpu');
    });

    renderer.domElement.addEventListener('pointerdown', event => { start = { x: event.clientX, y: event.clientY }; });
    renderer.domElement.addEventListener('pointerup', event => {
        if (!start || Math.hypot(event.clientX - start.x, event.clientY - start.y) > 5) return;
        const bounds = renderer.domElement.getBoundingClientRect();
        pointer.set((event.clientX - bounds.left) / bounds.width * 2 - 1, -(event.clientY - bounds.top) / bounds.height * 2 + 1);
        raycaster.setFromCamera(pointer, camera);
        for (const hit of raycaster.intersectObjects([...installed.values()], true)) {
            let selectedSlot;
            for (let object = hit.object; object && object !== group; object = object.parent) {
                if (!object.visible) { selectedSlot = null; break; }
                selectedSlot ??= object.userData.pcSlot;
            }
            if (selectedSlot) {
                selectSlot(selectedSlot);
                break;
            }
        }
    });

    function load(asset) {
        if (!models.has(asset)) {
            models.set(asset, loader.loadAsync(`/models/pc/${asset}.glb`).then(result => result.scene).catch(error => {
                models.delete(asset);
                throw error;
            }));
        }
        return models.get(asset);
    }

    function mountPoint(name) {
        return chassis.getObjectByName(`mount_${name}`)?.getWorldPosition(new THREE.Vector3());
    }

    function discard(object) {
        if (!object) return;
        object.removeFromParent();
        object.traverse(child => {
            child.geometry?.dispose();
            child.material?.dispose();
        });
    }

    function highlight(slot) {
        discard(highlightBox);
        const object = installed.get(slot);
        if (object && slot !== 'case') {
            highlightBox = new THREE.BoxHelper(object, 0x77c6a6);
            highlightBox.material.transparent = true;
            highlightBox.material.opacity = .58;
            scene.add(highlightBox);
        } else highlightBox = null;
        draw();
    }

    function addOverlay(clearance, gpu) {
        markedPoint = null;
        collisionPoint = null;
        focusClash.hidden = true;
        if (!clearance || !gpu) return;
        const pivot = mountPoint('gpu');
        if (!pivot) return;
        const max = metres(clearance.availableMm);
        const required = metres(clearance.requiredMm);
        const width = metres(gpu.part.specs.widthMm ?? 112);
        const depth = metres(gpu.part.specs.heightMm ?? 45);
        const base = pivot.clone().add(new THREE.Vector3(0, .026, width + .009));
        const end = base.clone().add(new THREE.Vector3(max, 0, 0));
        const points = [base, end, base.clone().add(new THREE.Vector3(0, -.008, 0)), base.clone().add(new THREE.Vector3(0, .008, 0)),
            end.clone().add(new THREE.Vector3(0, -.008, 0)), end.clone().add(new THREE.Vector3(0, .008, 0))];
        const material = new THREE.LineBasicMaterial({ color: 0xb8f0d6, depthTest: false, transparent: true, opacity: .9 });
        const guide = new THREE.LineSegments(new THREE.BufferGeometry().setFromPoints(points), material);
        guide.renderOrder = 4;
        overlay = new THREE.Group();
        overlay.add(guide);
        markedPoint = base.clone().lerp(end, .5);
        meter.textContent = `Khoảng trống ${new Intl.NumberFormat('vi-VN').format(clearance.availableMm)} mm`;
        if (required > max) {
            marker = new THREE.Mesh(new THREE.BoxGeometry(required - max, depth + .004, width + .004),
                new THREE.MeshBasicMaterial({ color: 0xff5d4b, transparent: true, opacity: .55, depthWrite: false, depthTest: false }));
            marker.position.copy(pivot).add(new THREE.Vector3((required + max) / 2, -depth / 2, width / 2));
            marker.renderOrder = 3;
            overlay.add(marker);
            collisionPoint = marker.position.clone();
            focusClash.hidden = false;
        }
        overlay.visible = lidOpen;
        scene.add(overlay);
    }

    function addHoses(pump, radiator) {
        for (const offset of [-.007, .007]) {
            const a = pump.clone().add(new THREE.Vector3(.024, offset, .034));
            const b = radiator.clone().add(new THREE.Vector3(.052, .182, offset));
            const curve = new THREE.CatmullRomCurve3([
                a, a.clone().add(new THREE.Vector3(.045, .026, .028)),
                b.clone().add(new THREE.Vector3(-.02, .028, .02)), b,
            ]);
            const tube = new THREE.Mesh(new THREE.TubeGeometry(curve, 26, .0058, 8, false),
                new THREE.MeshStandardMaterial({ color: 0x262d31, roughness: .88 }));
            tube.userData.disposeOnSwap = true;
            group.add(tube);
        }
    }

    async function assemble(state, active) {
        const token = ++generation;
        const selected = state.slots.filter(slot => slot.selected);
        const caseSlot = selected.find(slot => slot.key === 'case');
        if (!caseSlot) {
            host.hidden = true;
            fallback.hidden = false;
            controlsBar.hidden = true;
            find('[data-pc-scene-message]').textContent = 'Chọn vỏ máy để xem bố cục lắp ráp.';
            return;
        }
        const key = selected.map(slot => slot.selected.part.code).join(',');
        if (signature === key) {
            host.hidden = false;
            fallback.hidden = true;
            controlsBar.hidden = false;
            highlight(active);
            return;
        }
        const assets = await Promise.all(selected.map(slot => load(slot.selected.part.asset)));
        if (token !== generation) return;
        const differentCase = chassis?.userData.code !== caseSlot.selected.part.code;
        signature = key;
        discard(overlay);
        overlay = null;
        for (const object of group.children) if (object.userData.disposeOnSwap) {
            object.geometry.dispose();
            object.material.dispose();
        }
        group.clear();
        installed.clear();
        chassis = assets[selected.indexOf(caseSlot)].clone(true);
        chassis.userData.pcSlot = 'case';
        chassis.userData.code = caseSlot.selected.part.code;
        group.add(chassis);
        installed.set('case', chassis);
        lid = chassis.getObjectByName('side_panel');
        if (lid) lid.visible = !lidOpen;
        const cooler = selected.find(slot => slot.key === 'cooler')?.selected;
        const hasRadiator = cooler?.part.specs.form === 'front';
        const stockFans = chassis.getObjectByName('stock_front_fans');
        if (stockFans) stockFans.visible = !hasRadiator;
        chassis.updateMatrixWorld(true);
        selected.forEach((slot, index) => {
            if (slot.key === 'case') return;
            const part = assets[index].clone(true);
            part.userData.pcSlot = slot.key;
            const anchor = mountPoint(slot.key);
            if (!anchor) return;
            part.position.copy(anchor);
            group.add(part);
            installed.set(slot.key, part);
            if (slot.key === 'cooler' && hasRadiator) {
                const radiator = part.getObjectByName('radiator');
                const mount = mountPoint('radiator');
                if (radiator && mount) {
                    const gpuMount = mountPoint('gpu');
                    const limit = caseSlot.selected.part.specs.gpuFront360LimitMm;
                    if (gpuMount && limit > 0) mount.x = gpuMount.x + metres(limit);
                    radiator.position.copy(mount.clone().sub(anchor));
                    addHoses(anchor, mount);
                }
            }
        });
        addOverlay(state.fit.gpuClearance, selected.find(slot => slot.key === 'gpu')?.selected);
        defaultTarget = new THREE.Vector3(0, metres(caseSlot.selected.part.specs.heightMm ?? 400) / 2, 0);
        host.hidden = false;
        fallback.hidden = true;
        controlsBar.hidden = false;
        resize();
        if (differentCase || collisionView && !collisionPoint) reset();
        highlight(active);
    }

    renderer.domElement.addEventListener('webglcontextlost', event => {
        event.preventDefault();
        host.hidden = true;
        controlsBar.hidden = true;
        fallback.hidden = false;
        find('[data-pc-scene-message]').textContent = 'Trình duyệt đã tạm dừng 3D. Bảng kích thước vẫn dùng được.';
    });
    renderer.domElement.addEventListener('webglcontextrestored', () => {
        host.hidden = false;
        controlsBar.hidden = false;
        fallback.hidden = true;
        resize();
    });
    return { assemble, highlight };
}
