export function focusStep(heading) {
    const page = heading.closest(".wizard-page");
    heading.focus({ preventScroll: true });
    page.scrollTop = 0;
}
