export function focusStep(heading, selection) {
    if (selection) {
        heading.focus();
        heading.closest("section").scrollIntoView({ block: "nearest" });
        return;
    }
    const page = heading.closest(".wizard-page");
    heading.focus({ preventScroll: true });
    page.scrollTop = 0;
}
