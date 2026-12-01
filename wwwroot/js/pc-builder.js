const builder = document.querySelector('#pc-builder');
const form = document.querySelector('#pc-form');
const model = document.querySelector('#pc-state');

if (builder && form && model) {
    let state = JSON.parse(model.textContent);
    let active = state.activeSlot;
    let request;
    let viewer;
    let loadingViewer;
    let awaitingServer = false;
    let offerNativeSubmit = false;
    const storageKey = 'techzone-pc-build-v1';
    const one = selector => builder.querySelector(selector);
    const all = selector => [...builder.querySelectorAll(selector)];
    const format = new Intl.NumberFormat('vi-VN');
    const money = price => `${format.format(price)}đ`;
    const mm = value => `${format.format(value)} mm`;
    const statusText = {
        incomplete: 'Thiếu linh kiện', conflict: 'Có xung đột', verify: 'Cần xác minh', compatible: 'Phù hợp theo dữ liệu',
    };
    const selectFor = key => one(`[data-pc-select="${key}"]`);
    const sceneMessage = one('[data-pc-scene-message]');
    const add = one('[data-pc-add]');
    const filter = one('[data-pc-fit-only]');
    const load = one('[data-pc-load]');
    const notice = one('[data-pc-notice]');

    function setNotice(message) {
        notice.hidden = !message;
        notice.textContent = message ?? '';
    }

    function showActive(key) {
        const slot = state.slots.find(entry => entry.key === key);
        if (!slot) return;
        active = key;
        one('[data-pc-active]').value = key;
        one('[data-pc-slot-title]').textContent = slot.label;
        for (const panel of all('[data-pc-slot]')) panel.hidden = panel.dataset.pcSlot !== key;
        for (const button of all('[data-pc-piece]')) button.setAttribute('aria-pressed', String(button.dataset.pcPiece === key));
        const selected = slot.selected?.part;
        one('[data-pc-selected-info]').hidden = !selected;
        one('[data-pc-selected-name]').textContent = selected?.name ?? '';
        one('[data-pc-selected-spec]').textContent = selected ? `${selected.sku} · ${selected.summary}` : '';
        if (selected) one('[data-pc-source]').href = selected.source;
        viewer?.highlight(key);
    }

    function showOptions() {
        for (const slot of state.slots) {
            const selected = slot.selected?.part.code;
            const options = [new Option('Chưa chọn', '')];
            for (const choice of slot.choices) {
                if (filter.checked && choice.code !== selected && (choice.fit !== 'compatible' || choice.stock <= 0)) continue;
                const suffix = choice.stock <= 0 ? ' · Hết hàng' : choice.fit === 'conflict' ? ' · Xung đột' :
                    choice.fit === 'verify' ? ' · Cần xác minh' : '';
                options.push(new Option(`${choice.name} · ${money(choice.price)}${suffix}`, choice.code, false, choice.code === selected));
            }
            selectFor(slot.key).replaceChildren(...options);
        }
    }

    function showBom() {
        const rows = state.slots.map(slot => {
            const row = document.createElement('li');
            const label = document.createElement('span');
            label.className = 'text-muted';
            label.textContent = slot.label;
            row.append(label);
            const offer = slot.selected;
            if (!offer) {
                const empty = document.createElement('span');
                empty.textContent = 'Chưa chọn';
                row.append(empty);
                return row;
            }
            const link = document.createElement('a');
            link.href = `/Products/Details/${offer.productId}${offer.variantId ? `?variantId=${offer.variantId}` : ''}`;
            link.textContent = offer.variantName ? `${offer.part.name} ${offer.variantName}` : offer.part.name;
            const part = document.createElement('div');
            part.className = 'pc-bom-part';
            const sku = document.createElement('span');
            sku.className = 'pc-sku';
            sku.textContent = offer.part.sku;
            part.append(link, sku);
            const price = document.createElement('strong');
            price.textContent = money(offer.price);
            const stock = document.createElement('small');
            stock.textContent = offer.stock > 0 ? 'Còn hàng' : 'Hết hàng';
            row.append(part, price, stock);
            return row;
        });
        one('[data-pc-bom]').replaceChildren(...rows);
    }

    function showFit() {
        const fit = one('[data-pc-fit]');
        fit.dataset.status = state.fit.status;
        fit.textContent = statusText[state.fit.status];
        const issues = state.fit.checks.map(check => [check.status, check.message]);
        if (state.purchaseMessage) issues.push(['verify', state.purchaseMessage]);
        one('[data-pc-checks]').replaceChildren(...issues.map(([status, message]) => {
            const item = document.createElement('li');
            item.dataset.status = status;
            item.textContent = message;
            return item;
        }));
        const measure = state.fit.gpuClearance;
        one('[data-pc-measure]').hidden = !measure;
        one('[data-pc-gpu-length]').textContent = measure ? mm(measure.requiredMm) : '';
        one('[data-pc-gpu-limit]').textContent = measure ? mm(measure.availableMm) : '';
        one('[data-pc-choose-gpu]').hidden = !measure || measure.remainingMm >= 0;
    }

    function render() {
        const selected = state.slots.filter(slot => slot.selected);
        one('[data-pc-count]').textContent = `${selected.length} / ${state.slots.length}`;
        for (const slot of state.slots) {
            const item = one(`[data-pc-piece="${slot.key}"]`);
            const issue = state.fit.checks.find(check => check.slots.includes(slot.key));
            item.querySelector('[data-pc-piece-name]').textContent = slot.selected?.part.name ?? 'Chưa chọn';
            item.querySelector('[data-pc-thumb]').src = slot.selected?.imageUrl ?? '/images/placeholder.svg';
            const status = item.querySelector('[data-pc-piece-status]');
            status.hidden = !issue;
            status.dataset.status = issue?.status ?? '';
            status.textContent = issue ? statusText[issue.status] : '';
        }
        for (const link of all('[data-pc-preset]')) {
            const preset = state.presets.find(entry => entry.code === link.dataset.pcPreset);
            const applied = preset?.parts.every((code, index) => code === state.slots[index].selected?.part.code);
            link.classList.toggle('chip-active', Boolean(applied));
            if (applied) link.setAttribute('aria-current', 'true');
            else link.removeAttribute('aria-current');
        }
        const chassis = state.slots.find(slot => slot.key === 'case').selected;
        one('[data-pc-case-name]').textContent = chassis?.part.name ?? 'Chưa chọn vỏ máy';
        const poster = one('[data-pc-case-image]');
        poster.hidden = !chassis;
        if (chassis) { poster.alt = chassis.part.name; poster.src = chassis.imageUrl; }
        load.hidden = !chassis || !!viewer;
        if (!loadingViewer && !viewer) sceneMessage.textContent = chassis ? 'Ảnh vỏ máy' : 'Chọn vỏ máy để xem bố cục lắp ráp.';
        setNotice(state.notice);
        showOptions();
        showActive(active);
        showFit();
        showBom();
        one('[data-pc-quote]').value = state.quote ?? '';
        add.disabled = awaitingServer || !state.quote;
        one('[data-pc-total]').textContent = money(state.total);
        one('[data-pc-share]').href = state.shareUrl;
        if (viewer) void updateScene();
    }

    async function refresh() {
        request?.abort();
        const current = new AbortController();
        request = current;
        awaitingServer = true;
        add.disabled = true;
        setNotice('Đang kiểm tra cấu hình…');
        try {
            const response = await fetch(form.action, {
                method: 'POST', body: new FormData(form), headers: { Accept: 'application/json' }, signal: current.signal,
            });
            if (!response.ok) throw new Error(`HTTP ${response.status}`);
            const next = await response.json();
            if (current.signal.aborted) return;
            state = next;
            awaitingServer = false;
            offerNativeSubmit = false;
            one('[data-pc-inspect]').hidden = true;
            render();
            history.replaceState(null, '', state.shareUrl);
        } catch (error) {
            if (current.signal.aborted) return;
            awaitingServer = false;
            offerNativeSubmit = true;
            one('[data-pc-inspect]').hidden = false;
            setNotice('Chưa nhận được kết quả mới. Bấm Kiểm tra cấu hình để tải lại.');
        }
    }

    async function updateScene() {
        try {
            await viewer.assemble(state, active);
        } catch {
            one('[data-pc-fallback]').hidden = false;
            one('[data-pc-canvas]').hidden = true;
            sceneMessage.textContent = 'Chưa tải được mô hình. Bạn vẫn có thể xem bảng kích thước và chọn linh kiện.';
            load.hidden = false;
            one('[data-pc-controls]').hidden = true;
        }
    }

    async function openScene() {
        if (loadingViewer) return;
        loadingViewer = true;
        load.disabled = true;
        sceneMessage.textContent = 'Đang tải mô hình…';
        try {
            if (!viewer) {
                const { mountPcScene } = await import('./pc-scene.js');
                viewer = mountPcScene(builder, showActive);
            }
            await updateScene();
        } catch {
            sceneMessage.textContent = 'Chưa mở được mô hình 3D. Bạn vẫn có thể kiểm tra kích thước và chọn mua.';
            load.hidden = true;
        } finally {
            loadingViewer = false;
            load.disabled = false;
        }
    }

    function showShareStatus(text) {
        const message = one('[data-pc-share-status]');
        message.hidden = false;
        message.textContent = text;
    }

    function readSaved() {
        try {
            const saved = localStorage.getItem(storageKey);
            if (saved?.startsWith('/rap-pc?cauHinh=')) {
                const restore = one('[data-pc-restore]');
                restore.href = saved;
                restore.hidden = false;
            }
        } catch { /* A disabled storage provider leaves sharing available. */ }
    }

    builder.dataset.enhanced = '';
    for (const element of all('[data-pc-js], [data-pc-save]')) element.hidden = false;
    one('[data-pc-inspect]').hidden = true;
    for (const button of all('[data-pc-piece]')) button.addEventListener('click', () => {
        showActive(button.dataset.pcPiece);
        if (matchMedia('(max-width: 969px)').matches) selectFor(button.dataset.pcPiece).focus();
    });
    for (const select of all('[data-pc-select]')) select.addEventListener('change', () => void refresh());
    filter.addEventListener('change', showOptions);
    load.addEventListener('click', () => void openScene());
    one('[data-pc-choose-gpu]').addEventListener('click', () => {
        showActive('gpu');
        filter.checked = true;
        showOptions();
        const choices = selectFor('gpu');
        choices.focus();
        try { choices.showPicker?.(); } catch { /* A focused native select remains operable. */ }
    });
    form.addEventListener('submit', event => {
        if (event.submitter === add || offerNativeSubmit) return;
        event.preventDefault();
        void refresh();
    });
    for (const link of all('[data-pc-show-bom], .pc-parts-link')) {
        link.addEventListener('click', event => {
            event.preventDefault();
            const bom = one('#pc-components');
            bom.open = true;
            bom.scrollIntoView({ block: 'start' });
            bom.querySelector('summary').focus({ preventScroll: true });
        });
    }
    one('[data-pc-share]').addEventListener('click', async event => {
        event.preventDefault();
        const url = new URL(state.shareUrl, location.origin).href;
        try {
            await navigator.clipboard.writeText(url);
            showShareStatus('Đã sao chép liên kết cấu hình.');
        } catch {
            showShareStatus(url);
        }
    });
    one('[data-pc-save]').addEventListener('click', () => {
        try {
            localStorage.setItem(storageKey, state.shareUrl);
            readSaved();
            showShareStatus('Đã lưu cấu hình trên thiết bị này.');
        } catch { showShareStatus('Thiết bị đang chặn lưu bản ráp. Bạn có thể dùng liên kết cấu hình.'); }
    });
    readSaved();
    render();
    if (matchMedia('(min-width: 970px)').matches && !navigator.connection?.saveData && !load.hidden)
        void openScene();
}
