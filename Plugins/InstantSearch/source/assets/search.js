(() => {
    if (window.instantSearchReady) return;
    window.instantSearchReady = true;

    const config = () => document.querySelector("script[data-instant-search]")?.dataset ?? {};
    const cache = new Map();
    let panel = null;
    let input = null;
    let options = [];
    let active = -1;
    let timer;
    let request;
    let dialog = null;

    const pathOf = url => {
        try {
            const base = config().base || "";
            const path = new URL(url, location.href).pathname;
            return base && path.startsWith(base + "/") ? path.slice(base.length) : path;
        } catch {
            return "";
        }
    };

    const isSearch = element => element instanceof HTMLInputElement && element.name === "q" && element.form
        && ["/search", "/shop/search"].includes(pathOf(element.form.getAttribute("action") || "")) && element.type !== "hidden";

    const close = () => {
        clearTimeout(timer);
        request?.abort();
        panel?.remove();
        panel = null;
        options = [];
        active = -1;
        if (input) {
            input.setAttribute("aria-expanded", "false");
            input.removeAttribute("aria-activedescendant");
        }
    };

    const place = () => {
        if (!panel || !input) return;
        const host = panel.parentElement;
        const box = (input.closest("[data-instant-search-anchor]") ?? input).getBoundingClientRect();
        const width = Math.min(Math.max(box.width, 320), document.documentElement.clientWidth - 24);
        const rtl = getComputedStyle(input).direction === "rtl";
        const wanted = rtl ? box.right - width : box.left;
        const left = Math.min(Math.max(12, wanted), document.documentElement.clientWidth - width - 12);
        const origin = host === document.body ? { left: -scrollX, top: -scrollY } : host.getBoundingClientRect();
        const bodyBox = host === document.body && getComputedStyle(host).position !== "static" ? host.getBoundingClientRect() : null;
        panel.style.width = `${width}px`;
        panel.style.left = `${left - (bodyBox ? bodyBox.left : origin.left)}px`;
        panel.style.top = `${box.bottom + 6 - (bodyBox ? bodyBox.top : origin.top)}px`;
        panel.style.maxHeight = `${Math.max(200, innerHeight - box.bottom - 24)}px`;
    };

    const mark = index => {
        options[active]?.classList.remove("is-active");
        options[active]?.setAttribute("aria-selected", "false");
        active = index;
        const option = options[active];
        if (option) {
            option.classList.add("is-active");
            option.setAttribute("aria-selected", "true");
            option.scrollIntoView({ block: "nearest" });
            input.setAttribute("aria-activedescendant", option.id);
        } else {
            input.removeAttribute("aria-activedescendant");
        }
    };

    const make = (tag, className, text) => {
        const element = document.createElement(tag);
        element.className = className;
        if (text) element.textContent = text;
        return element;
    };

    const option = (url, className) => {
        const link = make("a", `is-option ${className}`);
        link.href = url;
        link.id = `is-option-${options.length}`;
        link.tabIndex = -1;
        link.setAttribute("role", "option");
        link.setAttribute("aria-selected", "false");
        options.push(link);
        return link;
    };

    const show = data => {
        panel?.remove();
        options = [];
        active = -1;
        panel = make("div", "is-panel");
        panel.id = "is-panel";
        panel.dir = getComputedStyle(input).direction;
        panel.setAttribute("role", "listbox");
        panel.setAttribute("aria-label", config().results || "");
        if (!data.groups.length) {
            const empty = make("p", "is-empty", data.empty);
            empty.setAttribute("role", "status");
            panel.append(empty);
        }
        data.groups.forEach((group, number) => {
            const section = make("div", "is-group");
            section.setAttribute("role", "group");
            section.setAttribute("aria-labelledby", `is-group-${number}`);
            const label = make("p", "is-label", group.label);
            label.id = `is-group-${number}`;
            section.append(label);
            group.items.forEach(item => {
                const link = option(item.url, "is-item");
                if (item.image) {
                    const image = make("img", "is-image");
                    image.src = item.image;
                    image.alt = "";
                    image.width = 44;
                    image.height = 44;
                    image.loading = "lazy";
                    link.append(image);
                }
                const words = make("span", "is-text");
                [["is-title", item.title], ["is-detail", item.detail]].forEach(([className, text]) => {
                    if (!text) return;
                    const line = make("span", className);
                    line.append(make("bdi", "", text));
                    words.append(line);
                });
                link.append(words);
                section.append(link);
            });
            if (group.more) {
                const more = option(group.more, "is-more");
                more.textContent = data.all;
                section.append(more);
            }
            panel.append(section);
        });
        (input.closest("dialog") ?? document.body).append(panel);
        window.htmx?.process(panel);
        input.setAttribute("aria-expanded", "true");
        input.setAttribute("aria-controls", "is-panel");
        place();
    };

    const search = async () => {
        const query = input.value.trim();
        request?.abort();
        if (query.length < 2) {
            close();
            return;
        }
        const scope = pathOf(input.form.getAttribute("action") || "") === "/shop/search" ? "shop" : "";
        const base = config().base || "";
        const url = `${base}/instant-search/results?q=${encodeURIComponent(query)}${scope ? "&scope=shop" : ""}`;
        const field = input;
        try {
            let data = cache.get(url);
            if (!data) {
                request = new AbortController();
                const response = await fetch(url, { headers: { Accept: "application/json" }, credentials: "same-origin", signal: request.signal });
                if (!response.ok) return;
                data = await response.json();
                if (cache.size > 40) cache.clear();
                cache.set(url, data);
            }
            if (field === input && field.isConnected && field.value.trim() === query && document.activeElement === field) show(data);
        } catch (error) {
            if (error.name !== "AbortError") close();
        }
    };

    const attach = element => {
        input = element;
        element.setAttribute("role", "combobox");
        element.setAttribute("aria-autocomplete", "list");
        element.setAttribute("autocomplete", "off");
        if (!element.hasAttribute("aria-expanded")) element.setAttribute("aria-expanded", "false");
    };

    const openWindow = () => {
        const data = config();
        dialog?.remove();
        dialog = make("dialog", "is-window");
        dialog.setAttribute("aria-label", data.label || "");
        const form = make("form", "is-form");
        form.action = `${data.base || ""}/search`;
        form.method = "get";
        form.setAttribute("role", "search");
        form.dataset.instantSearchAnchor = "";
        const field = make("input", "is-input");
        field.type = "text";
        field.enterKeyHint = "search";
        field.name = "q";
        field.maxLength = 100;
        field.placeholder = data.placeholder || "";
        field.setAttribute("aria-label", data.label || "");
        const button = make("button", "is-close");
        button.type = "button";
        button.setAttribute("aria-label", data.close || "");
        button.append(make("span", "", "×"));
        button.addEventListener("click", () => dialog.close());
        form.append(field, button);
        dialog.append(form);
        dialog.addEventListener("close", () => { close(); dialog?.remove(); dialog = null; });
        dialog.addEventListener("click", event => { if (event.target === dialog) dialog.close(); });
        document.body.append(dialog);
        dialog.showModal();
        field.focus();
    };

    document.addEventListener("input", event => {
        if (!isSearch(event.target)) return;
        if (input !== event.target) close();
        attach(event.target);
        clearTimeout(timer);
        timer = setTimeout(search, 180);
    });

    document.addEventListener("focusin", event => {
        if (isSearch(event.target)) {
            if (input !== event.target) close();
            attach(event.target);
            if (event.target.value.trim().length > 1 && !panel) search();
        } else if (panel && !panel.contains(event.target)) {
            close();
        }
    });

    document.addEventListener("keydown", event => {
        if (event.target !== input || !panel || event.isComposing) return;
        if (event.key === "ArrowDown" || event.key === "ArrowUp") {
            event.preventDefault();
            const step = event.key === "ArrowDown" ? 1 : -1;
            const next = active + step;
            mark(next < -1 ? options.length - 1 : next >= options.length ? -1 : next);
        } else if (event.key === "Enter" && options[active]) {
            event.preventDefault();
            options[active].click();
        } else if (event.key === "Escape") {
            event.preventDefault();
            event.stopPropagation();
            close();
        }
    }, true);

    document.addEventListener("pointerdown", event => {
        if (panel && !panel.contains(event.target) && event.target !== input) close();
    });

    document.addEventListener("click", event => {
        if (panel?.contains(event.target)) {
            if (event.target.closest("a")) setTimeout(() => dialog?.close(), 0);
            return;
        }
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || !config().window) return;
        const link = event.target.closest?.("a[href]");
        if (!link || link.target || pathOf(link.href) !== "/search" || new URL(link.href).search || typeof HTMLDialogElement === "undefined") return;
        event.preventDefault();
        event.stopImmediatePropagation();
        openWindow();
    }, true);

    addEventListener("resize", place);
    addEventListener("scroll", place, { passive: true, capture: true });
    document.addEventListener("sp:page", () => { close(); dialog?.close(); });
})();
