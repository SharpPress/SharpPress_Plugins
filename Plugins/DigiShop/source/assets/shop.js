(() => {
    document.documentElement.classList.add("shop-js");
    const counters = () => document.querySelectorAll("[data-shop-cart-count]");

    const showCount = (count, text) => {
        counters().forEach(element => {
            element.textContent = text ?? String(count);
            element.hidden = !count;
        });
    };

    if (counters().length) {
        fetch("/shop/cart/summary", { headers: { Accept: "application/json" }, credentials: "same-origin" })
            .then(response => response.ok ? response.json() : null)
            .then(data => { if (data) showCount(data.count, data.countText); })
            .catch(() => showCount(0));
    }

    document.querySelectorAll("[data-shop-add]").forEach(form => {
        form.addEventListener("submit", async event => {
            if (!window.fetch || !form.checkValidity()) return;
            event.preventDefault();
            const status = form.querySelector("[data-shop-status]");
            const buttons = document.querySelectorAll(`button[type=submit][form="${form.id}"], #${form.id} button[type=submit]`);
            buttons.forEach(button => { button.disabled = true; });
            try {
                const response = await fetch(form.action, { method: "POST", body: new FormData(form), headers: { Accept: "application/json" }, credentials: "same-origin" });
                const data = await response.json();
                showCount(data.count, data.countText);
                if (status) {
                    status.className = "shop-add-status " + (data.ok ? "is-ok" : "is-error");
                    status.textContent = data.message + " ";
                    if (data.ok) {
                        const link = document.createElement("a");
                        link.href = data.cartUrl;
                        link.textContent = data.cartLabel;
                        status.append(link);
                    }
                }
            } catch {
                form.submit();
            } finally {
                buttons.forEach(button => { button.disabled = false; });
            }
        });
    });

    document.querySelectorAll("[data-stepper]").forEach(stepper => {
        const input = stepper.querySelector("input[type=number]");
        if (!input) return;
        stepper.querySelectorAll("[data-step]").forEach(button => {
            button.hidden = false;
            button.addEventListener("click", () => {
                const min = Number(input.min || 0);
                const max = Number(input.max || 999);
                const next = Math.min(max, Math.max(min, (Number(input.value) || 0) + Number(button.dataset.step)));
                if (String(next) === input.value) return;
                input.value = String(next);
                input.dispatchEvent(new Event("change", { bubbles: true }));
            });
        });
    });

    let cartTimer;
    document.querySelectorAll("[data-autosubmit-change]").forEach(input => {
        input.addEventListener("change", () => {
            clearTimeout(cartTimer);
            cartTimer = setTimeout(() => input.form?.requestSubmit(), 600);
        });
    });

    document.querySelectorAll("[data-autosubmit]").forEach(select => {
        select.form?.querySelector("[data-autosubmit-button]")?.setAttribute("hidden", "");
        select.addEventListener("change", () => select.form?.requestSubmit());
    });

    const gallery = document.querySelector("[data-gallery]");
    if (gallery) {
        const main = gallery.querySelector("[data-gallery-main]");
        const thumbs = [...gallery.querySelectorAll("[data-gallery-thumb]")];
        const select = index => {
            const thumb = thumbs[(index + thumbs.length) % thumbs.length];
            if (!thumb || !main) return;
            main.src = thumb.getAttribute("href");
            thumbs.forEach(item => item.setAttribute("aria-current", item === thumb ? "true" : "false"));
            thumb.focus();
        };
        thumbs.forEach((thumb, index) => {
            thumb.addEventListener("click", event => { event.preventDefault(); select(index); });
            thumb.addEventListener("keydown", event => {
                const rtl = getComputedStyle(gallery).direction === "rtl";
                if (event.key === "ArrowRight") { event.preventDefault(); select(index + (rtl ? -1 : 1)); }
                if (event.key === "ArrowLeft") { event.preventDefault(); select(index + (rtl ? 1 : -1)); }
            });
        });
    }

    const panel = document.querySelector("[data-filter-panel]");
    const opener = document.querySelector("[data-filter-open]");
    if (panel && opener) {
        const closer = panel.querySelector("[data-filter-close]");
        opener.hidden = false;
        if (closer) closer.hidden = false;
        const setOpen = open => {
            panel.classList.toggle("is-open", open);
            opener.setAttribute("aria-expanded", String(open));
            document.body.classList.toggle("shop-sheet-open", open);
            if (open) panel.querySelector("input, button, a")?.focus();
            else opener.focus();
        };
        opener.addEventListener("click", () => setOpen(true));
        closer?.addEventListener("click", () => setOpen(false));
        document.addEventListener("keydown", event => { if (event.key === "Escape" && panel.classList.contains("is-open")) setOpen(false); });
    }

    const sticky = document.querySelector("[data-sticky-buy]");
    const buyForm = document.getElementById("shop-buy");
    if (sticky && buyForm && "IntersectionObserver" in window) {
        sticky.hidden = false;
        new IntersectionObserver(entries => {
            sticky.classList.toggle("is-visible", !entries[0].isIntersecting);
        }).observe(buyForm);
    }

    const pad = value => String(value).padStart(2, "0");
    const lang = document.documentElement.lang || "en";
    const digits = new Intl.NumberFormat(lang, { useGrouping: false });
    const timers = [...document.querySelectorAll("[data-countdown]")];
    const tick = () => {
        const now = Date.now();
        timers.forEach(element => {
            const end = Date.parse(element.dataset.countdown);
            const time = element.querySelector("time");
            if (!time || Number.isNaN(end)) return;
            const left = Math.max(0, Math.floor((end - now) / 1000));
            const days = Math.floor(left / 86400);
            const clock = [Math.floor(left % 86400 / 3600), Math.floor(left % 3600 / 60), left % 60].map(value => pad(value).replace(/\d/g, d => digits.format(Number(d)))).join(":");
            time.textContent = days > 0 ? `${digits.format(days)} · ${clock}` : clock;
            if (left === 0) element.classList.add("is-over");
        });
    };
    if (timers.length) {
        tick();
        setInterval(tick, 1000);
    }
})();
