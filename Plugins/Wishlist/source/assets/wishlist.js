(() => {
    if (window.wishlistReady) return;
    window.wishlistReady = true;

    let state = null;
    let queue = Promise.resolve();

    const send = body => {
        const next = queue.then(() => fetch("/shop/wishlist/toggle", { method: "POST", body, headers: { Accept: "application/json" }, credentials: "same-origin" }));
        queue = next.catch(() => {});
        return next;
    };

    const buttonsFor = id => document.querySelectorAll(`[data-wishlist="${id}"]`);

    const load = async () => {
        const response = await fetch("/shop/wishlist/state", { headers: { Accept: "application/json" }, credentials: "same-origin" });
        if (!response.ok) throw new Error(String(response.status));
        state = await response.json();
        return state;
    };

    const page = async () => {
        document.querySelectorAll("[data-wishlist-copy]").forEach(button => {
            if (navigator.clipboard) button.hidden = false;
        });

        const buttons = document.querySelectorAll("[data-wishlist]");
        if (!buttons.length) return;
        try {
            const { ids } = await load();
            buttons.forEach(button => {
                button.setAttribute("aria-pressed", String(ids.includes(Number(button.dataset.wishlist))));
                button.hidden = false;
            });
        } catch {
            state = null;
        }
    };

    document.addEventListener("click", async event => {
        const copy = event.target.closest?.("[data-wishlist-copy]");
        if (copy) {
            const input = document.getElementById(copy.dataset.wishlistCopy);
            try {
                await navigator.clipboard.writeText(input.value);
                copy.textContent = copy.dataset.copied;
            } catch {
                input.select();
            }
            return;
        }

        const button = event.target.closest?.("[data-wishlist]");
        if (!button || !state) return;
        event.preventDefault();
        if (button.disabled) return;
        const id = button.dataset.wishlist;
        const body = new FormData();
        body.append(state.field, state.token);
        body.append("productId", id);
        button.disabled = true;
        try {
            const response = await send(body);
            const data = await response.json();
            if (response.ok) buttonsFor(id).forEach(item => item.setAttribute("aria-pressed", String(data.saved)));
            const status = document.querySelector("[data-wishlist-status]");
            if (status) status.textContent = data.message;
            else if (!response.ok) button.title = data.message;
        } catch {
            if (button.form) button.form.submit();
        } finally {
            button.disabled = false;
        }
    });

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", page);
    else page();
    document.addEventListener("sp:page", page);
})();
