(() => {
    const key = "academy.finished";
    const read = () => {
        try {
            const saved = JSON.parse(localStorage.getItem(key) ?? "[]");
            return new Set(Array.isArray(saved) ? saved.map(String) : []);
        } catch {
            return new Set();
        }
    };

    const paint = () => {
        const finished = read();
        const number = new Intl.NumberFormat(document.documentElement.lang || undefined);
        document.querySelectorAll("[data-ac-lesson]").forEach(item => {
            const done = finished.has(item.dataset.acLesson);
            item.classList.toggle("is-done", done);
            item.querySelector("[data-ac-done]").hidden = !done;
        });

        document.querySelectorAll("[data-ac-course]").forEach(course => {
            const lessons = course.dataset.acCourse.split(",").filter(Boolean);
            const done = lessons.filter(id => finished.has(id)).length;
            const progress = course.querySelector("[data-ac-progress]");
            if (progress) {
                progress.hidden = done === 0;
                progress.querySelector(".ac-track div").style.inlineSize = `${lessons.length ? done / lessons.length * 100 : 0}%`;
                progress.querySelector("[data-ac-count]").textContent = progress.dataset.text.replace("{0}", number.format(done)).replace("{1}", number.format(lessons.length));
            }

            const start = course.querySelector("[data-ac-start]");
            const next = lessons.findIndex(id => !finished.has(id));
            const url = done > 0 && next >= 0 ? course.dataset.urls?.split("|")[next] : null;
            if (start && url) {
                start.href = url;
                start.textContent = course.dataset.continue;
            }
        });

        document.querySelectorAll("[data-ac-finish]").forEach(button => {
            const done = finished.has(button.dataset.acFinish);
            button.hidden = false;
            button.setAttribute("aria-pressed", String(done));
            button.textContent = done ? button.dataset.done : button.dataset.todo;
        });
    };

    paint();
    if (window.academyReady) return;
    window.academyReady = true;

    document.addEventListener("click", event => {
        const button = event.target.closest?.("[data-ac-finish]");
        if (!button) return;
        const finished = read();
        if (!finished.delete(button.dataset.acFinish)) finished.add(button.dataset.acFinish);
        try {
            localStorage.setItem(key, JSON.stringify([...finished]));
        } catch {
            return;
        }
        paint();
    });

    document.addEventListener("htmx:afterSettle", paint);
    addEventListener("storage", event => { if (event.key === key) paint(); });
})();
