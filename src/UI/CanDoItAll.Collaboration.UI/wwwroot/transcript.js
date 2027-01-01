class CollaborationTranscript extends HTMLElement {
    connectedCallback() {
        this.addEventListener("scroll", this.onScroll);
        this.layout = new ResizeObserver(() => this.restore());
        this.layout.observe(this);
        this.changes = new MutationObserver(() => this.restore());
        this.changes.observe(this, {
            childList: true,
            subtree: true,
            attributeFilter: ["data-jump", "data-anchor-id", "data-first-sequence", "data-last-sequence", "data-tail-sequence", "data-has-newer"]
        });
        this.restore();
    }

    disconnectedCallback() {
        this.removeEventListener("scroll", this.onScroll);
        this.changes.disconnect();
        this.layout.disconnect();
    }

    onScroll() {
        const reachedTop = this.scrollTop <= 2 && this.previousTop > 2;
        this.capture();
        if (reachedTop) {
            this.parentElement.querySelector("[data-load-older]")?.click();
        }
    }

    capture() {
        this.previousTop = this.scrollTop;
        this.atLatest = this.dataset.hasNewer !== "true" && this.scrollHeight - this.clientHeight - this.scrollTop <= 2;
        const latest = this.parentElement.querySelector("[data-latest]");
        if (latest) {
            latest.hidden = this.atLatest;
        }
        const tail = BigInt(this.dataset.tailSequence);
        if (this.atLatest || this.seenTail === undefined) {
            this.seenTail = tail;
        }
        const notice = this.parentElement.querySelector("[data-history-notice]");
        if (notice) {
            notice.hidden = tail <= this.seenTail;
        }

        // Find the first partially visible message, including when it is taller than the viewport.
        const messages = this.firstElementChild.children;
        const top = this.getBoundingClientRect().top;
        let low = 0;
        let high = messages.length - 1;
        while (low < high) {
            const mid = Math.floor((low + high) / 2);
            if (messages[mid].getBoundingClientRect().bottom <= top) {
                low = mid + 1;
            } else {
                high = mid;
            }
        }
        this.anchor = messages[low];
        this.offset = this.anchor.getBoundingClientRect().top - top;
    }

    restore() {
        if (!this.firstElementChild?.childElementCount || !this.clientHeight) {
            return;
        }
        this.layout.observe(this.firstElementChild);
        const { anchorId, jump } = this.dataset;
        const linked = anchorId && anchorId !== this.linkedId && this.querySelector(`[data-message-id="${anchorId}"]`);
        if (linked) {
            const rect = linked.getBoundingClientRect();
            this.scrollTop += rect.top - this.getBoundingClientRect().top - Math.max(0, (this.clientHeight - rect.height) / 2);
        } else if (jump !== this.jump || this.atLatest || !this.anchor) {
            this.scrollTop = this.scrollHeight;
        } else if (this.contains(this.anchor)) {
            this.scrollTop += this.anchor.getBoundingClientRect().top - this.getBoundingClientRect().top - this.offset;
        } else {
            // An explicit page request can evict the reader's message at the opposite limit.
            this.scrollTop = BigInt(this.anchor.dataset.sequence) < BigInt(this.dataset.firstSequence) ? 0 : this.scrollHeight;
        }
        this.linkedId = anchorId;
        this.jump = jump;
        this.capture();
        this.dataset.scrollReady = "true";
    }
}

customElements.define("cda-collaboration-transcript", CollaborationTranscript);
