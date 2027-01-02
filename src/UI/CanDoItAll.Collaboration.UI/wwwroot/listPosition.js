const positions = new WeakMap();
const searchPositions = new WeakMap();

export function restore(element, key, capacity) {
    const workspace = element?.closest('[data-testid="private-workspace"]');
    if (!workspace || element.dataset.positionKey === key) {
        return;
    }
    const store = capacity > 0 ? searchPositions : positions;
    if (!store.has(workspace)) {
        store.set(workspace, new Map());
    }
    const offsets = store.get(workspace);
    const top = element.scrollTop || offsets.get(key) || 0;
    offsets.delete(key);
    offsets.set(key, top);
    while (capacity > 0 && offsets.size > capacity) {
        offsets.delete(offsets.keys().next().value);
    }
    element.dataset.positionKey = key;
    element.scrollTop = top;
    if (capacity > 0) {
        const reveal = () => {
            const row = element.querySelector('[aria-current="true"]');
            if (!element.isConnected || !row) {
                return;
            }
            const list = element.getBoundingClientRect();
            const item = row.getBoundingClientRect();
            if (item.bottom <= list.top || item.top >= list.bottom) {
                element.scrollTop += item.top - list.top - (list.height - item.height) / 2;
            }
        };
        new MutationObserver(reveal).observe(element, { subtree: true, attributes: true, attributeFilter: ["aria-current"] });
        reveal();
    }
    element.addEventListener("scroll", () => {
        if (element.isConnected && element.clientHeight > 0) {
            offsets.set(key, element.scrollTop);
        }
    }, { passive: true });
}
