const openers = new WeakMap();

function dismissWithEscape(event) {
    if (event.key !== "Escape" || event.defaultPrevented || event.isComposing) return;
    const window = event.target.closest("[data-node-settings-close]");
    if (!window || event.target.closest("dialog, [role=dialog], [role=alertdialog], [aria-expanded=true]")) return;
    const close = window.querySelector(`header button[aria-label=${CSS.escape(window.dataset.nodeSettingsClose)}]`);
    if (close) {
        event.preventDefault();
        event.stopPropagation();
        close.focus({ preventScroll: true });
        close.click();
    }
}

export function focusWindow(host, windowId) {
    host.addEventListener("keydown", dismissWithEscape);
    const windows = [...host.querySelectorAll("[data-cda-overlay-window]")];
    const stage = host.closest("[data-cda-overlay-container], .cw-stage-surface, .wgl-workbench-stage");
    const frame = stage?.closest("[data-cda-overlay-frame], .cw-workbench-frame, .wgl-workbench-shell") ?? stage;
    const active = host.ownerDocument.activeElement;
    let target;
    if (windowId) {
        target = windows.find(element => element.dataset.cdaOverlayWindow === windowId);
        if (!target) return;
        if (frame?.contains(active) && !host.contains(active)) {
            openers.set(host, active);
        }
    } else {
        target = windows.sort((left, right) => Number(right.style.zIndex) - Number(left.style.zIndex))[0];
    }

    if (target) {
        const title = target.querySelector("h3");
        title.tabIndex = -1;
        title.focus({ preventScroll: true });
        return;
    }

    const opener = openers.get(host);
    openers.delete(host);
    if (opener?.isConnected && !opener.disabled) {
        opener.focus({ preventScroll: true });
    } else if (stage) {
        const canvas = stage.querySelector(".cw-canvas-host[tabindex]") ?? stage;
        if (!canvas.hasAttribute("tabindex")) canvas.tabIndex = -1;
        canvas.focus({ preventScroll: true });
    }
}
