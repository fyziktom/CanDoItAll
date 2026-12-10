const passwordField = document.getElementById("shared-password");
const visibilityToggle = document.getElementById("shared-password-toggle");
if (passwordField && visibilityToggle) {
    visibilityToggle.hidden = false;
    visibilityToggle.addEventListener("click", () => {
        const reveal = passwordField.type === "password";
        passwordField.type = reveal ? "text" : "password";
        visibilityToggle.setAttribute("aria-pressed", String(reveal));
        visibilityToggle.setAttribute("aria-label", reveal ? "Hide password" : "Show password");
        visibilityToggle.querySelector("span").textContent = reveal ? "visibility_off" : "visibility";
    });
    window.addEventListener("pagehide", () => {
        passwordField.type = "password";
        visibilityToggle.setAttribute("aria-pressed", "false");
        visibilityToggle.setAttribute("aria-label", "Show password");
        visibilityToggle.querySelector("span").textContent = "visibility";
        visibilityToggle.querySelector("span").textContent = "visibility";
    });
}
