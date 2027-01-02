export function connect(root, editor) {
    const input = root.querySelector("input");
    const menu = root.querySelector('[role="listbox"]');
    input.setAttribute("role", "combobox");
    input.setAttribute("aria-autocomplete", "list");
    input.setAttribute("aria-controls", menu.id);
    input.setAttribute("aria-expanded", "false");
    input.autocomplete = "off";

    let active;
    function close() {
        if (menu.matches(":popover-open")) menu.hidePopover();
        input.setAttribute("aria-expanded", "false");
        input.removeAttribute("aria-activedescendant");
        active?.removeAttribute("aria-selected");
        active = null;
        window.removeEventListener("resize", close);
        document.removeEventListener("scroll", scroll, true);
    }

    function scroll(event) {
        if (!menu.contains(event.target)) close();
    }

    function open() {
        close();
        if (!input.matches(":focus") || !input.value.trim() || !menu.childElementCount || input.disabled) return;
        const box = root.getBoundingClientRect();
        const below = window.innerHeight - box.bottom;
        const above = below < 200 && box.top > below;
        menu.style.width = box.width + "px";
        menu.style.left = box.left + "px";
        menu.style.maxHeight = Math.min(240, (above ? box.top : below) - 12) + "px";
        menu.showPopover();
        menu.style.top = (above ? box.top - menu.offsetHeight - 4 : box.bottom + 4) + "px";
        input.setAttribute("aria-expanded", "true");
        window.addEventListener("resize", close);
        document.addEventListener("scroll", scroll, true);
    }

    new MutationObserver(open).observe(menu, { childList: true });
    input.addEventListener("focus", open);
    input.addEventListener("blur", close);
    input.addEventListener("input", event => {
        close();
        if (!event.isComposing && input.value.includes(",")) commit(event, input.value);
    });
    menu.addEventListener("click", close);

    // The shared editor slugifies typed values. Conversation labels preserve spaces, case and punctuation.
    async function commit(event, value) {
        event.stopPropagation();
        if (event.key !== "Tab") event.preventDefault();
        close();
        const pending = input.value;
        input.value = "";
        const accepted = await editor.invokeMethodAsync("CommitTextAsync", value);
        if (!accepted && !input.value) input.value = pending;
    }

    input.addEventListener("paste", event => {
        const pasted = event.clipboardData.getData("text/plain");
        if (pasted.includes(",")) {
            commit(event, input.value.slice(0, input.selectionStart) + pasted + input.value.slice(input.selectionEnd));
        }
    });

    input.addEventListener("keydown", event => {
        if (event.isComposing || event.keyCode === 229) return;
        if (menu.matches(":popover-open")) {
            if (event.key === "Escape") {
                event.preventDefault();
                event.stopPropagation();
                close();
                return;
            }
            if (event.key === "ArrowDown" || event.key === "ArrowUp") {
                event.preventDefault();
                event.stopPropagation();
                active?.removeAttribute("aria-selected");
                active = event.key === "ArrowDown"
                    ? active?.nextElementSibling ?? menu.firstElementChild
                    : active?.previousElementSibling ?? menu.lastElementChild;
                active.setAttribute("aria-selected", "true");
                active.scrollIntoView({ block: "nearest" });
                input.setAttribute("aria-activedescendant", active.id);
                return;
            }
            if (active && event.key === "Enter") {
                event.preventDefault();
                event.stopPropagation();
                active.click();
                return;
            }
        }
        if (["Enter", "Tab", ","].includes(event.key) && input.value.trim()) commit(event, input.value);
    });
}
