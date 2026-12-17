import { decodeRequest, inputLines, log, send, type Session } from "./protocol.js";
import { simulate } from "./simulator.js";

const stopping = new AbortController();
let session: Session | undefined;
let active: Promise<void> | undefined;
let run = 0;
let badRequests = 0;

function execute(work: Promise<void>): void {
  active = work.catch(() => {
    if (!stopping.signal.aborted) {
      log("error", "operation_failed");
      process.exitCode = 1;
      process.stdin.destroy();
    }
  }).finally(() => { active = undefined; });
}

process.stdout.on("error", () => {
  stopping.abort();
  process.stdin.destroy();
});

try {
  for await (const line of inputLines(process.stdin)) {
    const request = line === undefined ? undefined : decodeRequest(line);
    if (!request) {
      if (++badRequests <= 5) log("warning", "invalid_request");
      if (badRequests >= 20) break;
      continue;
    }
    const id = request.id;
    if (request.op === "stop") {
      stopping.abort();
      await send({ kind: "response", id, ok: true });
      break;
    }
    if (request.op === "open" && !session) {
      session = request.args;
      await send({ kind: "response", id, ok: true, node: process.version });
      if (session.origin === "simulated") {
        await send({ kind: "status", state: "connected" });
      } else {
        const context = session;
        execute(import("./real.js").then(({ runReal }) => runReal(context, stopping.signal, send)));
      }
      continue;
    }
    if (request.op === "simulate" && session?.origin === "simulated" && !active) {
      await send({ kind: "response", id, ok: true });
      execute(simulate(session, request.args, `${session.attempt}-${++run}`, stopping.signal, send));
      continue;
    }
    await send({ kind: "response", id, ok: false, code: active ? "busy" : "wrongMode" });
  }
} catch {
  if (!stopping.signal.aborted) {
    log("error", "ipc_closed");
    process.exitCode = 1;
  }
} finally {
  stopping.abort();
  await active;
  process.stdin.destroy();
}
