(() => {
    "use strict";

    const bundlePath =
        document.querySelector("[data-nacara-search]")?.dataset.bundle || "/pagefind/";

    const DOCS = { label: "Docs" };
    const ALL = { label: "All" };

    const categoryPrefix = "category:";

    const pageCategory = () => {
        const marker = document.querySelector(`[data-pagefind-filter^="${categoryPrefix}"]`);
        return marker?.dataset.pagefindFilter.slice(categoryPrefix.length).trim();
    };

    let loading = null;
    let opener = null;

    const element = (name, attributes = {}, children = []) => {
        const node = document.createElement(name);
        for (const [key, value] of Object.entries(attributes)) node.setAttribute(key, value);
        node.append(...children);
        return node;
    };

    const setupScopes = async (instance, bar) => {
        const categories = await new Promise((resolve, reject) => {
            instance.on("filters", ({ available }) =>
                resolve(Object.keys(available?.category || {}).sort()),
            );
            instance.on("error", reject);
            instance.triggerFilters({});
        });

        if (categories.length === 0) return;

        const scopes = [DOCS, ...categories.map((label) => ({ label, category: label })), ALL];

        const filtersOf = (scope) =>
            scope === ALL
                ? {}
                : scope === DOCS
                  ? { not: { category: { any: categories } } }
                  : { category: scope.category };

        const buttons = scopes.map((scope) => {
            const count = element("span", { class: "nacara-search__count" });
            const button = element("button", { type: "button" }, [scope.label, count]);
            button.addEventListener("click", () => select(scope));
            scope.button = button;
            scope.count = count;
            return button;
        });

        const select = (scope) => {
            for (const other of scopes) {
                other.button.setAttribute("aria-pressed", String(other === scope));
            }
            instance.triggerFilters(filtersOf(scope));
        };

        instance.on("results", (result) => {
            const total = result.unfilteredResultCount;
            const counts = result.totalFilters?.category || {};

            for (const scope of scopes) {
                if (!total) {
                    scope.count.textContent = "";
                    continue;
                }

                scope.count.textContent = String(
                    scope === ALL
                        ? total
                        : scope === DOCS
                          ? total - categories.reduce((sum, name) => sum + (counts[name] || 0), 0)
                          : counts[scope.category] || 0,
                );
            }
        });

        bar.append(...buttons);
        bar.hidden = false;

        const own = pageCategory();
        select(scopes.find((scope) => scope.category && scope.category === own) || DOCS);
    };

    const load = () =>
        (loading ||= (async () => {
            const styles = document.createElement("link");
            styles.rel = "stylesheet";
            styles.href = `${bundlePath}pagefind-component-ui.css`;
            document.head.append(styles);

            await new Promise((resolve, reject) => {
                const script = document.createElement("script");
                script.type = "module";
                script.src = `${bundlePath}pagefind-component-ui.js`;
                script.onload = resolve;
                script.onerror = reject;
                document.head.append(script);
            });

            // pagefind-config is read once, when the component connects.
            const config = document.createElement("pagefind-config");
            config.setAttribute("bundle-path", bundlePath);
            document.body.append(config);

            const scopes = element("div", {
                class: "nacara-search__scopes",
                role: "group",
                "aria-label": "Search in",
                hidden: "",
            });

            document.body.append(
                element("pagefind-modal", {}, [
                    element("pagefind-modal-header", {}, [element("pagefind-input")]),
                    scopes,
                    element("pagefind-modal-body", {}, [
                        element("pagefind-summary"),
                        element("pagefind-results"),
                    ]),
                    element("pagefind-modal-footer", {}, [element("pagefind-keyboard-hints")]),
                ]),
            );

            opener = document.createElement("pagefind-modal-trigger");
            opener.className = "nacara-search__opener";
            opener.setAttribute("hide-shortcut", "");
            document.body.append(opener);

            await customElements.whenDefined("pagefind-modal-trigger");

            const instance = window.PagefindComponents.getInstanceManager().getInstance("default");
            await setupScopes(instance, scopes);
        })().catch(() => {
            loading = null;
            throw new Error("Pagefind could not be loaded");
        }));

    const open = async () => {
        try {
            await load();
        } catch {
            return;
        }

        // The button inside the trigger carries the click handler.
        (opener.querySelector("button") || opener).click();
    };

    const isApple = /Mac|iPhone|iPad|iPod/.test(navigator.platform || navigator.userAgent);

    for (const hint of document.querySelectorAll("[data-nacara-search-shortcut]")) {
        hint.textContent = isApple ? "⌘ K" : "Ctrl K";
    }

    document.addEventListener("click", (event) => {
        if (event.target.closest("[data-nacara-search]")) open();
    });

    // Once Pagefind is loaded its own trigger listens for the chord, and two openers would fight.
    document.addEventListener("keydown", (event) => {
        if (!loading && (event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
            event.preventDefault();
            open();
            return;
        }

        const typing =
            /^(input|textarea|select)$/i.test(event.target.tagName) ||
            event.target.isContentEditable;

        if (event.key === "/" && !typing) {
            event.preventDefault();
            open();
        }
    });
})();
