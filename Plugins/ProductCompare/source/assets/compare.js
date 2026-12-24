(() => {
    if (window.productCompareReady) return;
    window.productCompareReady = true;

    const name = "digishop_compare";
    const max = 4;

    const read = () => {
        const pair = document.cookie.split("; ").find(item => item.startsWith(name + "="));
        return pair ? decodeURIComponent(pair.slice(name.length + 1)).split(".").filter(id => /^\d+$/.test(id)).slice(0, max) : [];
    };

    const write = ids => {
        const secure = location.protocol === "https:" ? "; secure" : "";
        document.cookie = `${name}=${ids.join(".")}; path=/; max-age=${ids.length ? 2592000 : 0}; samesite=lax${secure}`;
    };

    const show = () => {
        const ids = read();
        const buttons = [...document.querySelectorAll("[data-compare]")];
        buttons.forEach(button => {
            button.setAttribute("aria-pressed", String(ids.includes(button.dataset.compare)));
            button.hidden = false;
        });

        let bar = document.querySelector(".compare-bar");
        if (!buttons.length) {
            bar?.remove();
            return;
        }
        if (!bar) {
            bar = document.createElement("a");
            bar.className = "compare-bar";
            bar.href = "/shop/compare";
            bar.setAttribute("role", "status");
            (document.querySelector(".digishop") ?? document.body).append(bar);
        }
        const count = new Intl.NumberFormat(document.documentElement.lang || "en").format(ids.length);
        bar.textContent = `${buttons[0].dataset.open} (${count})`;
        bar.hidden = ids.length === 0;
    };

    document.addEventListener("click", event => {
        const button = event.target.closest?.("[data-compare]");
        if (!button) return;
        event.preventDefault();
        const ids = read();
        const id = button.dataset.compare;
        if (ids.includes(id)) {
            write(ids.filter(other => other !== id));
        } else if (ids.length >= max) {
            const bar = document.querySelector(".compare-bar");
            if (bar) bar.textContent = button.dataset.full;
            return;
        } else {
            write([...ids, id]);
        }
        show();
    });

    document.addEventListener("change", event => {
        if (!event.target.matches?.("[data-compare-differences]")) return;
        document.querySelector(".compare-table")?.classList.toggle("is-differences", event.target.checked);
    });

    const page = () => {
        document.querySelectorAll("[data-compare-filter]").forEach(label => { label.hidden = false; });
        show();
    };

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", page);
    else page();
    document.addEventListener("sp:page", page);
})();
