const passwordField = document.getElementById("shared-password");
const visibilityToggle = document.getElementById("shared-password-toggle");
if (passwordField && visibilityToggle) {
    const setVisibility = reveal => {
        passwordField.type = reveal ? "text" : "password";
        visibilityToggle.setAttribute("aria-pressed", String(reveal));
        visibilityToggle.setAttribute("aria-label", reveal ? "Hide password" : "Show password");
    };
    visibilityToggle.hidden = false;
    visibilityToggle.addEventListener("click", () => setVisibility(passwordField.type === "password"));
    window.addEventListener("pagehide", () => setVisibility(false));
}
