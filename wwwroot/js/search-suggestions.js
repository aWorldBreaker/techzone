(function () {
    'use strict';

    const form = document.querySelector('.search[data-suggestions-url]');
    if (!form) return;

    const input = form.elements.namedItem('TuKhoa');
    const list = document.getElementById('search-suggestions');
    const status = form.querySelector('[role="status"]');
    let timer;
    let request;
    let activeIndex = -1;

    input.setAttribute('role', 'combobox');
    input.setAttribute('aria-autocomplete', 'list');
    input.setAttribute('aria-controls', list.id);
    input.setAttribute('aria-expanded', 'false');

    function close() {
        window.clearTimeout(timer);
        timer = undefined;
        request?.abort();
        request = undefined;
        input.setAttribute('aria-expanded', 'false');
        input.removeAttribute('aria-activedescendant');
        list.hidden = true;
        list.replaceChildren();
        status.textContent = '';
        activeIndex = -1;
    }

    function schedule() {
        close();
        const keyword = input.value.trim();
        if (keyword.length < 2 || keyword.length > 200) return;

        timer = window.setTimeout(async () => {
            timer = undefined;
            const controller = new AbortController();
            request = controller;

            try {
                const url = new URL(form.dataset.suggestionsUrl, window.location.href);
                url.searchParams.set('TuKhoa', keyword);
                const response = await fetch(url, { signal: controller.signal });
                if (!response.ok) return;
                const products = await response.json();
                if (controller.signal.aborted) return;

                products.forEach((product, index) => {
                    const option = document.createElement('li');
                    option.id = `${list.id}-${index}`;
                    option.setAttribute('role', 'option');
                    option.setAttribute('aria-selected', 'false');
                    const image = document.createElement('img');
                    image.src = product.image || '/images/placeholder.svg';
                    image.alt = '';
                    image.width = image.height = 48;
                    image.decoding = 'async';
                    const label = document.createElement('span');
                    const name = document.createElement('strong');
                    name.textContent = product.name;
                    const category = document.createElement('small');
                    category.textContent = product.category;
                    label.append(name, category);
                    option.append(image, label);
                    option.addEventListener('click', () => window.location.assign(product.url));
                    list.append(option);
                });

                if (products.length > 0) {
                    list.hidden = false;
                    input.setAttribute('aria-expanded', 'true');
                }
                status.textContent = products.length > 0
                    ? `${products.length} gợi ý sản phẩm.`
                    : 'Không có gợi ý sản phẩm.';
            } catch {
                // Form tìm kiếm thông thường vẫn gửi được khi yêu cầu gợi ý thất bại.
            } finally {
                if (request === controller) request = undefined;
            }
        }, 180);
    }

    input.addEventListener('focus', schedule);
    input.addEventListener('input', event => { if (!event.isComposing) schedule(); });
    input.addEventListener('compositionstart', close);
    input.addEventListener('compositionend', schedule);
    input.addEventListener('blur', close);
    list.addEventListener('mousedown', event => event.preventDefault());
    form.addEventListener('submit', close);

    input.addEventListener('keydown', event => {
        if (event.isComposing) return;
        if (event.key === 'Escape' && (!list.hidden || timer !== undefined || request)) {
            event.preventDefault();
            event.stopPropagation();
            close();
            return;
        }
        if (list.hidden) return;

        const options = list.children;
        if (event.key === 'Enter' && activeIndex >= 0) {
            event.preventDefault();
            options[activeIndex].click();
            return;
        }
        if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') return;

        event.preventDefault();
        options[activeIndex]?.setAttribute('aria-selected', 'false');
        activeIndex = event.key === 'ArrowDown'
            ? (activeIndex + 1) % options.length
            : (activeIndex <= 0 ? options.length - 1 : activeIndex - 1);
        const option = options[activeIndex];
        option.setAttribute('aria-selected', 'true');
        input.setAttribute('aria-activedescendant', option.id);
        option.scrollIntoView({ block: 'nearest' });
    });
})();
