(() => {
    const show = () => {
        if (navigator.clipboard) document.querySelectorAll("[data-ad-copy]").forEach(button => { button.hidden = false; });
    };

    show();
    if (window.arcadeReady) return;
    window.arcadeReady = true;

    document.addEventListener("htmx:afterSettle", show);
    document.addEventListener("click", async event => {
        const button = event.target.closest?.("[data-ad-copy]");
        if (!button) return;
        const label = button.querySelector("span");
        button.dataset.text ??= label.textContent;
        try {
            await navigator.clipboard.writeText(button.dataset.adCopy);
        } catch {
            return;
        }
        label.textContent = button.dataset.copied;
        clearTimeout(button.timer);
        button.timer = setTimeout(() => { label.textContent = button.dataset.text; }, 2000);
    });
})();
