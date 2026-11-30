document.querySelectorAll('form[data-advice-submit]').forEach(form => {
    const button = form.querySelector('button[type="submit"]');
    const label = button.textContent;

    form.addEventListener('submit', () => {
        form.setAttribute('aria-busy', 'true');
        button.disabled = true;
        button.textContent = 'Đang xử lý…';
    });

    window.addEventListener('pageshow', () => {
        form.removeAttribute('aria-busy');
        button.disabled = false;
        button.textContent = label;
    });
});
