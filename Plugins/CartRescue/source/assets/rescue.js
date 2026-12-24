(() => {
    if (window.cartRescueReady) return;
    window.cartRescueReady = true;

    let last = "";

    const setup = () => {
        const element = document.querySelector("[data-cart-rescue]");
        const form = element?.closest("form");
        const email = form?.querySelector("input[name=email]");
        return element && email ? { element, form, email } : null;
    };

    const save = () => {
        const parts = setup();
        if (!parts) return;
        const { element, form, email } = parts;
        const box = element.querySelector("input[type=checkbox]");
        const wanted = !box || box.checked;
        const address = email.value.trim();
        const valid = address.length > 0 && email.checkValidity();
        const state = wanted ? (valid ? address : last) : "remove";
        if (state === last || (state === "remove" && last === "")) return;

        const body = new FormData();
        const token = form.querySelector("input[name=__RequestVerificationToken]") ?? form.querySelector("input[type=hidden]");
        body.append(token.name, token.value);
        if (state === "remove") body.append("remove", "1");
        else body.append("email", address);
        last = state === "remove" ? "" : state;
        fetch("/shop/cart-rescue", { method: "POST", body, credentials: "same-origin", keepalive: true }).catch(() => { last = ""; });
    };

    const page = () => {
        last = "";
        const parts = setup();
        if (!parts) return;
        parts.element.hidden = false;
        if (parts.email.value) save();
    };

    document.addEventListener("change", event => {
        if (event.target.matches?.("[data-cart-rescue] input, input[name=email]")) save();
    });

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", page);
    else page();
    document.addEventListener("sp:page", page);
})();
