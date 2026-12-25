(() => {
    if (window.boutiqueReady) return;
    window.boutiqueReady = true;

    const opened = () => document.querySelector("[data-bq-search][open]");

    document.addEventListener("toggle", event => {
        if (event.target.matches?.("[data-bq-search]") && event.target.open) event.target.querySelector("input")?.focus();
    }, true);

    document.addEventListener("click", event => {
        const search = opened();
        if (search && !search.contains(event.target) && !event.target.closest(".is-panel")) search.open = false;
    });

    document.addEventListener("keydown", event => {
        const search = opened();
        if (event.key !== "Escape" || !search || document.querySelector(".is-panel")) return;
        search.open = false;
        search.querySelector("summary")?.focus();
    });
})();
