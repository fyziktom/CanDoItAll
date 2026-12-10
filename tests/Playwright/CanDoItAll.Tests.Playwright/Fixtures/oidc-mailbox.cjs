const net = require("node:net");
const fs = require("node:fs");

net.createServer(socket => {
    socket.setEncoding("utf8");
    let pending = "";
    let message = null;
    socket.write("220 fixture SMTP ready\r\n");
    socket.on("data", chunk => {
        pending += chunk;
        if (pending.length > 512_000) {
            socket.destroy();
            return;
        }
        let boundary;
        while ((boundary = pending.indexOf("\r\n")) >= 0) {
            const line = pending.slice(0, boundary);
            pending = pending.slice(boundary + 2);
            if (message !== null) {
                if (line === ".") {
                    fs.writeFileSync("/tmp/recovery-message", message.join("\n"), { mode: 0o600 });
                    message = null;
                    socket.write("250 accepted\r\n");
                } else {
                    message.push(line);
                }
            } else if (/^DATA$/i.test(line)) {
                message = [];
                socket.write("354 end with dot\r\n");
            } else if (/^QUIT$/i.test(line)) {
                socket.end("221 bye\r\n");
                return;
            } else {
                socket.write("250 OK\r\n");
            }
        }
    });
    socket.on("error", () => socket.destroy());
}).listen(2525, "127.0.0.1");
