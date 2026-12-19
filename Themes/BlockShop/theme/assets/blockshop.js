(() => {
    const digits = document.documentElement.lang.startsWith("fa") ? "۰۱۲۳۴۵۶۷۸۹" : null;
    const local = text => digits ? String(text).replace(/\d/g, digit => digits[digit]) : String(text);

    document.addEventListener("click", event => {
        const button = event.target.closest("[data-bs-copy]");
        if (!button || !navigator.clipboard) return;
        navigator.clipboard.writeText(button.dataset.bsCopy).then(() => {
            const label = button.querySelector("[data-label]");
            if (!label || button.classList.contains("is-copied")) return;
            const original = label.textContent;
            label.textContent = button.dataset.copied || original;
            button.classList.add("is-copied");
            setTimeout(() => { label.textContent = original; button.classList.remove("is-copied"); }, 1600);
        }).catch(() => { });
    });

    const players = () => {
        document.querySelectorAll("[data-bs-players]:not([data-ready])").forEach(box => {
            box.dataset.ready = "1";
            const address = box.dataset.bsPlayers;
            if (!/^[A-Za-z0-9.\-:]{3,100}$/.test(address)) return;
            const controller = new AbortController();
            const timer = setTimeout(() => controller.abort(), 6000);
            fetch("https://api.mcsrvstat.us/3/" + encodeURIComponent(address), { signal: controller.signal, credentials: "omit", referrerPolicy: "no-referrer" })
                .then(response => response.ok ? response.json() : null)
                .then(data => {
                    if (!data) return;
                    const online = data.online && data.players && Number.isFinite(data.players.online);
                    box.textContent = online ? (box.dataset.online || "{count}").replace("{count}", local(data.players.online)) : box.dataset.offline;
                    box.classList.toggle("is-offline", !online);
                    box.hidden = false;
                })
                .catch(() => { })
                .finally(() => clearTimeout(timer));
        });
    };

    players();
    document.addEventListener("sp:page", players);
})();
