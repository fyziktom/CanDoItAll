const passwordField = document.getElementById("shared-password");
const visibilityToggle = document.getElementById("shared-password-toggle");
if (passwordField && visibilityToggle) {
    const setVisibility = reveal => {
        passwordField.type = reveal ? "text" : "password";
        visibilityToggle.setAttribute("aria-pressed", String(reveal));
        visibilityToggle.setAttribute("aria-label", reveal ? "Hide password" : "Show password");
    };
    visibilityToggle.hidden = false;
    visibilityToggle.addEventListener("click", () => {
        setVisibility(passwordField.type === "password");
        passwordField.focus({ preventScroll: true });
    });
    const form = passwordField.form;
    const account = form.elements.namedItem("username");
    form.addEventListener("keydown", event => {
        if (event.key !== "Enter" || event.isComposing || event.defaultPrevented ||
            (event.target !== account && event.target !== passwordField)) {
            return;
        }
        event.preventDefault();
        if (event.repeat) {
            return;
        }
        if (event.target === account && account.value && !passwordField.value) {
            passwordField.focus();
            return;
        }
        form.requestSubmit();
    });
    window.addEventListener("pagehide", () => setVisibility(false));
}
