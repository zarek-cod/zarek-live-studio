import { spawn } from "node:child_process";
import { randomUUID } from "node:crypto";
import { createInterface } from "node:readline";
import { fileURLToPath } from "node:url";

const username = process.argv[2]?.replace(/^@/, "").toLowerCase();
if (process.argv.length !== 3 || !username || !/^[a-z0-9_](?:[a-z0-9_.]{0,22}[a-z0-9_])?$/.test(username)) {
  console.error("Uso: node tests/manual/probe-live.mjs @usuario_autorizado");
  process.exit(2);
}

const connector = fileURLToPath(new URL("../../services/tiktok-connector/dist/index.js", import.meta.url));
const child = spawn(process.execPath, [connector], { stdio: ["pipe", "pipe", "ignore"], windowsHide: true });
const session = randomUUID();
const result = { origin: "real", connected: false, comments: 0 };
let stopped = false;

function send(op, args = {}) {
  child.stdin.write(JSON.stringify({ v: 1, kind: "request", id: randomUUID(), op, args }) + "\n");
}

function stop() {
  if (stopped) return;
  stopped = true;
  if (child.stdin.writable) {
    send("stop");
    child.stdin.end();
  }
  setTimeout(() => { if (child.exitCode === null) child.kill(); }, 1500).unref();
}

const deadline = setTimeout(() => {
  result.deadlineReached = true;
  stop();
}, 22_000);

child.stdin.on("error", stop);
child.on("error", () => { result.fault = "connectorProcess"; });
child.on("close", code => {
  clearTimeout(deadline);
  console.log(JSON.stringify({ ...result, processExitCode: code }, null, 2));
  process.exitCode = code === 0 && result.comments > 0 ? 0 : 1;
});

createInterface({ input: child.stdout }).on("line", line => {
  const message = JSON.parse(line);
  if (message.kind === "response" && message.ok && message.connectorVersion) {
    result.connectorVersion = message.connectorVersion;
  }
  if (message.kind === "status" && !stopped) {
    result.state = message.state;
    if (message.state === "connected") {
      result.connected = true;
    } else if (["error", "offline", "ended", "disconnected"].includes(message.state)) {
      result.fault = message.code;
      if (message.diagnostic) {
        const { stage, cause, httpStatus } = message.diagnostic;
        result.diagnostic = { stage, cause, httpStatus, retryable: message.retryable };
      }
      stop();
    }
  }
  if (!stopped && result.connected && message.kind === "event" && message.event?.origin === "real" &&
      message.event.session === session && message.event.type === "comment") {
    result.comments++;
    stop();
  }
});

send("open", { session, origin: "real", username, attempt: 0 });
