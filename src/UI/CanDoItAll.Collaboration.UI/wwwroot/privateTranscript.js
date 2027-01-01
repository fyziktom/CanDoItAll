import "./transcript.js";

export function watch(viewport, receiver, position) {
    if (!viewport?.isConnected) {
        return;
    }
    if (position) {
        const entry = viewport.querySelector(`[data-message-id="${position.messageId}"]`);
        if (entry) {
            viewport.scrollTop += entry.getBoundingClientRect().top - viewport.getBoundingClientRect().top - position.offset;
            viewport.capture();
        }
    }

    // The shared transcript measures the visible row before this listener runs.
    let timer;
    const save = () => {
        clearTimeout(timer);
        if (!viewport.isConnected || !viewport.anchor) {
            return;
        }
        const id = viewport.atLatest ? null : viewport.anchor.dataset.messageId;
        receiver.invokeMethodAsync("RememberPosition", id, viewport.offset)
            .catch(error => console.debug("Private transcript disconnected.", error.name));
    };
    viewport.addEventListener("scroll", () => {
        clearTimeout(timer);
        timer = setTimeout(save, 120);
    }, { passive: true });
    viewport.addEventListener("focusout", save);
    viewport.dataset.positionReady = "true";
}
