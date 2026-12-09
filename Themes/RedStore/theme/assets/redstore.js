(() => {
    const pad = value => String(value).padStart(2, "0");
    const digits = document.documentElement.lang.startsWith("fa") ? "۰۱۲۳۴۵۶۷۸۹" : null;
    const local = text => digits ? text.replace(/\d/g, digit => digits[digit]) : text;

    document.querySelectorAll("[data-rs-countdown]").forEach(box => {
        const end = Date.parse(box.dataset.rsCountdown);
        const time = box.querySelector("time");
        if (!time || Number.isNaN(end)) return;
        const tick = () => {
            const left = Math.max(0, Math.floor((end - Date.now()) / 1000));
            const hours = Math.floor(left / 3600);
            time.textContent = local(`${pad(hours)}:${pad(Math.floor(left / 60) % 60)}:${pad(left % 60)}`);
            if (left === 0) { box.hidden = true; return false; }
            return true;
        };
        if (tick()) {
            const timer = setInterval(() => { if (!tick()) clearInterval(timer); }, 1000);
        }
    });

    document.querySelectorAll("[data-rs-drag]").forEach(rail => {
        let startX = 0;
        let startScroll = 0;
        let pointer = null;
        let moved = false;

        rail.addEventListener("pointerdown", event => {
            if (event.pointerType !== "mouse" || event.button !== 0) return;
            pointer = event.pointerId;
            startX = event.clientX;
            startScroll = rail.scrollLeft;
            moved = false;
        });

        rail.addEventListener("pointermove", event => {
            if (event.pointerId !== pointer) return;
            const distance = event.clientX - startX;
            if (!moved && Math.abs(distance) < 6) return;
            if (!moved) {
                moved = true;
                rail.setPointerCapture(pointer);
                rail.classList.add("is-dragging");
            }
            rail.scrollLeft = startScroll - distance;
        });

        const stop = event => {
            if (event.pointerId !== pointer) return;
            pointer = null;
            rail.classList.remove("is-dragging");
        };
        rail.addEventListener("pointerup", stop);
        rail.addEventListener("pointercancel", stop);

        rail.addEventListener("click", event => {
            if (!moved) return;
            event.preventDefault();
            event.stopPropagation();
            moved = false;
        }, true);

        rail.addEventListener("dragstart", event => event.preventDefault());
    });

    const menu = document.getElementById("rs-categories");
    if (menu) {
        document.addEventListener("click", event => {
            if (menu.open && !menu.contains(event.target)) menu.open = false;
        });
        document.addEventListener("keydown", event => {
            if (event.key === "Escape" && menu.open) {
                menu.open = false;
                menu.querySelector("summary")?.focus();
            }
        });
    }
})();
