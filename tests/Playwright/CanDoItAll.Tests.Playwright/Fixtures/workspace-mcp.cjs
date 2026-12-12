const { spawn } = require("node:child_process");
const { createInterface } = require("node:readline");

async function run() {
    const input = [];
    for await (const chunk of process.stdin) input.push(chunk);
    const { cli, output, url, password } = JSON.parse(Buffer.concat(input).toString());
    const child = spawn(process.execPath, [cli, "--headless", "--isolated", "--browser", "chrome",
        "--ignore-https-errors", "--viewport-size", "1920x1080", "--output-dir", output], {
        cwd: output, stdio: ["pipe", "pipe", "ignore"], windowsHide: true
    });
    const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
    let number = 0;
    function send(value) { child.stdin.write(JSON.stringify({ jsonrpc: "2.0", ...value }) + "\n"); }
    async function request(method, params) {
        const id = ++number;
        send({ id, method, params });
        for (;;) {
            const next = await lines.next();
            if (next.done) throw Error("MCP transport closed");
            const message = JSON.parse(next.value);
            if (message.id !== id) continue;
            if (message.error) throw Error("MCP protocol rejected " + method);
            return message.result;
        }
    }
    let step = "initialization";
    async function tool(name, args) {
        const result = await request("tools/call", { name, arguments: args });
        if (result.isError) throw Error(step + " / " + name);
        return result.content.map(block => block.text || "").join("\n");
    }
    async function check(name, expression) {
        step = name;
        const value = await tool("browser_evaluate", { function: "() => (" + expression + ") ? 'CHECK_PASSED' : 'CHECK_FAILED'" });
        if (!value.includes('### Result\n"CHECK_PASSED"') && !value.includes('### Result\nCHECK_PASSED')) throw Error(name);
    }
    async function checkPasswordIcon(token) {
        await tool("browser_evaluate", { function: "async () => { await document.fonts.ready; }" });
        await check("rendered password icon " + token, `(() => {
            const icons = [...document.querySelectorAll('#shared-password-toggle [aria-hidden=true]')]
                .filter(icon => icon.getClientRects().length > 0);
            if (icons.length !== 1 || icons[0].textContent.trim() !== ${JSON.stringify(token)}) return false;
            const style = getComputedStyle(icons[0]);
            const range = document.createRange();
            range.selectNodeContents(icons[0]);
            const widthInEm = range.getBoundingClientRect().width / parseFloat(style.fontSize);
            return style.fontFamily.includes('Material Symbols Rounded') &&
                [...document.fonts].some(font => font.family.includes('Material Symbols Rounded') && font.status === 'loaded') &&
                widthInEm > 0.6 && widthInEm < 1.5;
        })()`);
    }
    try {
        await request("initialize", { protocolVersion: "2025-03-26", capabilities: {}, clientInfo: { name: "workspace-acceptance", version: "1" } });
        send({ method: "notifications/initialized" });
        await tool("browser_navigate", { url });
        step = "sign-in form";
        await checkPasswordIcon("visibility");
        await tool("browser_click", { target: "#shared-password-toggle" });
        await check("password disclosed", "document.querySelector('#shared-password').type === 'text'");
        await checkPasswordIcon("visibility_off");
        await tool("browser_click", { target: "#shared-password-toggle" });
        await check("password concealed", "document.querySelector('#shared-password').type === 'password'");
        step = "administrator login";
        await tool("browser_type", { target: "input[name=username]", text: "admin" });
        await tool("browser_type", { target: "#shared-password", text: password });
        await tool("browser_click", { target: "form.shared-signin-form button[type=submit]" });
        await tool("browser_wait_for", { text: "Sign out" });
        await check("header alignment", `(() => {
            const status = document.querySelector('[aria-label="Workspace status"]').getBoundingClientRect();
            const logout = [...document.querySelectorAll('button')].find(e => e.textContent.includes('Sign out')).getBoundingClientRect();
            return Math.abs(status.y + status.height / 2 - logout.y - logout.height / 2) <= 3;
        })()`);
        step = "account settings";
        await tool("browser_navigate", { url: url + "/settings?tab=api-access" });
        await tool("browser_wait_for", { text: "MCP reviewer" });
        await check("bounded adjacent account cards", `(() => {
            const cards = [...document.querySelectorAll('[data-testid="api-user-card"]')].map(e => e.getBoundingClientRect());
            return cards.length === 2 && Math.abs(cards[0].y - cards[1].y) <= 2 &&
                cards[0].right <= cards[1].left && cards[0].width < 450;
        })()`);
        step = "shared resource assignment";
        await tool("browser_click", { target: "[data-testid=api-user-card]:first-child [data-testid=open-account-access]" });
        await tool("browser_wait_for", { text: "No matching resources" });
        await check("resource tabs and search", `(() => {
            const dialog = document.querySelector('[data-testid="account-access-dialog"]');
            const tabs = [...dialog.querySelectorAll('[role="tab"]')];
            return tabs.length === 4 && ["Projects", "Workflows", "Processes", "Agents"].every((title, index) =>
                tabs[index].textContent.includes(title)) && tabs[0].getAttribute('aria-selected') === 'true' &&
                !!dialog.querySelector('input[aria-label="Resource name"]');
        })()`);
        console.log("PASS sign-in, password visibility, one-row header, two adjacent cards, assignment dialog");
    } finally {
        child.stdin.end();
        child.kill();
    }
}
run().catch(error => { console.error(error.message); process.exitCode = 1; });
