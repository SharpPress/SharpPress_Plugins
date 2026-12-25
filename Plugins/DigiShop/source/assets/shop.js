(() => {
    if (window.digiShopReady) return;
    window.digiShopReady = true;

    document.documentElement.classList.add("shop-js");
    const counters = () => document.querySelectorAll("[data-shop-cart-count]");

    const showCount = (count, text) => {
        counters().forEach(element => {
            element.textContent = text ?? String(count);
            element.hidden = !count;
        });
    };

    let cartTimer;
    let countdown;
    let observer;
    let closeSheet = null;

    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && closeSheet) closeSheet();
    });

    document.addEventListener("change", event => {
        const select = event.target;
        if (!(select instanceof HTMLSelectElement) || select.id !== "shop-saved-address") return;
        const option = select.selectedOptions[0];
        if (!option) return;
        ["name", "phone", "address", "city", "region", "postalCode"].forEach(key => {
            const input = document.getElementById(`shop-${key}`);
            if (input instanceof HTMLInputElement) input.value = option.dataset[key] ?? "";
        });
    });

    let checkoutTurn = 0;
    document.addEventListener("change", async event => {
        const input = event.target;
        if (!(input instanceof HTMLInputElement) || !["shippingMethodId", "gatewayId"].includes(input.name) || !input.form?.matches(".shop-checkout")) return;
        const turn = ++checkoutTurn;
        const data = new FormData(input.form);
        data.set("applyCredit", "1");
        try {
            const response = await fetch(input.form.getAttribute("action"), { method: "POST", body: data, credentials: "same-origin" });
            if (!response.ok || turn !== checkoutTurn) return;
            const fresh = new DOMParser().parseFromString(await response.text(), "text/html");
            [".shop-summary", ".shop-place", input.name === "shippingMethodId" ? "#shop-gatewayId" : ""].filter(Boolean).forEach(selector => {
                const current = document.querySelector(selector);
                const next = fresh.querySelector(selector);
                if (current && next) current.replaceWith(document.importNode(next, true));
            });
        } catch {
            return;
        }
    });

    const say = (form, ok, message, url, label) => {
        const status = form.querySelector("[data-shop-status]");
        if (!status) return;
        status.className = "shop-add-status " + (ok ? "is-ok" : "is-error");
        status.textContent = message + " ";
        if (!url) return;
        const link = document.createElement("a");
        link.href = url;
        link.textContent = label;
        status.append(link);
        window.htmx?.process(link);
    };

    const send = async (form, body) => {
        const response = await fetch(form.getAttribute("action"), { method: "POST", body, headers: { Accept: "application/json" }, credentials: "same-origin" });
        const data = await response.json();
        showCount(data.count, data.countText);
        document.querySelectorAll("[data-shop-cart-total]").forEach(element => { element.textContent = data.subtotal; });
        say(form, data.ok, data.message, data.ok ? data.cartUrl : "", data.cartLabel);
    };

    let pass = null;

    document.addEventListener("submit", async event => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.matches("[data-shop-quick]")) return;
        event.preventDefault();
        if (form.dataset.sending) return;
        form.dataset.sending = "1";
        const button = event.submitter;
        const body = new FormData(form);
        if (button?.name) body.set(button.name, button.value);
        window.sharpPressBusy?.(button, true);
        try {
            if (!pass) {
                const response = await fetch("/shop/cart/summary?form=1", { headers: { Accept: "application/json" }, credentials: "same-origin" });
                pass = await response.json();
            }
            body.set(pass.field, pass.token);
            await send(form, body);
        } catch {
            pass = null;
            location.href = form.closest(".shop-card")?.querySelector(".shop-card-link")?.href ?? "/shop";
        } finally {
            delete form.dataset.sending;
            window.sharpPressBusy?.(button, false);
        }
    });

    const pad = value => String(value).padStart(2, "0");

    const page = () => {
        clearInterval(countdown);
        observer?.disconnect();
        closeSheet = null;
        document.body.classList.remove("shop-sheet-open");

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
                const buttons = document.querySelectorAll(`button[type=submit][form="${form.id}"], #${form.id} button[type=submit]`);
                buttons.forEach(button => { button.disabled = true; window.sharpPressBusy?.(button, true); });
                try {
                    await send(form, new FormData(form));
                } catch {
                    form.submit();
                } finally {
                    buttons.forEach(button => { button.disabled = false; window.sharpPressBusy?.(button, false); });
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
            closeSheet = () => { if (panel.classList.contains("is-open")) setOpen(false); };
        }

        const sticky = document.querySelector("[data-sticky-buy]");
        const buyForm = document.getElementById("shop-buy");
        if (sticky && buyForm && "IntersectionObserver" in window) {
            sticky.hidden = false;
            observer = new IntersectionObserver(entries => {
                sticky.classList.toggle("is-visible", !entries[0].isIntersecting);
            });
            observer.observe(buyForm);
        }

        const digits = new Intl.NumberFormat(document.documentElement.lang || "en", { useGrouping: false });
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
            countdown = setInterval(tick, 1000);
        }
    };

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", page);
    else page();
    document.addEventListener("sp:page", page);
})();
