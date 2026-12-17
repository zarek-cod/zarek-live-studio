import { readFileSync } from "node:fs";
import { Ajv } from "ajv";

export const maxLineBytes = 16_384;
export type Origin = "real" | "simulated";
export type Fault = "invalidAccount" | "offline" | "network" | "provider" | "access" | "rateLimit" | "timeout"
  | "dns" | "tls" | "webSocket" | "http" | "unavailable" | "incompatible" | "dependency" | "internal"
  | "unknown" | "restricted";
export type Stage = "idle" | "validateUser" | "resolveProfile" | "checkLive" | "resolveRoom"
  | "prepareConnection" | "webSocket" | "firstMessage" | "normalizeEvents" | "established";
export type Diagnostic = {
  id: string; at: string; connectorVersion: string; nodeVersion: string; stage: Stage; fault: Fault;
  exceptionType?: string; cause?: string; httpStatus?: number; webSocketCode?: number;
  elapsedMs: number; attempt: number; retryAfterSeconds?: number;
};
export type Session = { session: string; origin: Origin; username: string; attempt: number };
export type Scenario =
  | "comment" | "gift" | "streak" | "join" | "follow" | "share" | "like" | "viewers"
  | "error" | "disconnect" | "reconnect" | "end" | "normal" | "burst" | "duplicates"
  | "outOfOrder" | "unicode" | "long" | "invalid" | "crash";
export type Simulation = { scenario: Scenario; count: number; seed: number };
type Request = { v: 1; kind: "request"; id: string } & (
  { op: "open"; args: Session } | { op: "simulate"; args: Simulation } | { op: "stop"; args: Record<string, never> }
);

export type Viewer = { handle?: string; name?: string; role?: "moderator" | "subscriber" | "gifter" | "follower" };
type Payloads = {
  comment: { text: string; truncated?: true };
  gift: { quantity: number; final: boolean; giftId?: string; name?: string; streakId?: string;
    diamondsPerItem?: number; streak?: boolean };
  join: Record<string, never>;
  follow: Record<string, never>;
  share: Record<string, never>;
  like: { count: number; total?: number };
  viewers: { count: number };
  liveStart: Record<string, never>;
  liveEnd: { reason: "ended" | "suspended" };
};
type EventBody = { [T in keyof Payloads]: { type: T; payload: Payloads[T] } }[keyof Payloads];
export type EventDraft = EventBody & { id: string; at: string; user?: Viewer };
export type Output =
  | { kind: "response"; id: string; ok: boolean; node?: string; connectorVersion?: string; code?: "busy" | "wrongMode" | "invalidRequest" }
  | { kind: "status"; state: "connected" | "offline" | "ended" | "disconnected" | "error"; code?: Fault;
      terminal?: boolean; retryable?: boolean; retryAfterSeconds?: number; diagnostic?: Diagnostic }
  | { kind: "progress"; stage: Stage }
  | { kind: "event"; event: EventDraft & { v: 1; session: string; origin: Origin } };
export type Send = (message: Output) => Promise<void>;

const schema = JSON.parse(readFileSync(new URL("./ipc-v1.schema.json", import.meta.url), "utf8"));
export const connectorVersion: string = JSON.parse(readFileSync(new URL("../package.json", import.meta.url), "utf8")).version;
const ajv = new Ajv({ strict: true });
ajv.addSchema(schema);
const isRequest = ajv.getSchema<Request>("urn:zarek:ipc:v1#/definitions/request")!;
const isEvent = ajv.getSchema("urn:zarek:ipc:v1#/definitions/eventMessage")!;

export function decodeRequest(text: string): Request | undefined {
  try {
    const value: unknown = JSON.parse(text);
    return isRequest(value) ? value as Request : undefined;
  } catch {
    return undefined;
  }
}

export function log(level: "warning" | "error", code: string): void {
  // Diagnostics accept only internal codes. Never serialize upstream error text or viewer fields.
  process.stderr.write(JSON.stringify({ level, code, at: new Date().toISOString() }) + "\n");
}

export function writeLine(line: string): Promise<void> {
  return new Promise((resolve, reject) => {
    process.stdout.write(line + "\n", "utf8", error => error ? reject(error) : resolve());
  });
}

export const send: Send = async message => {
  const versioned = { ...message, v: 1 };
  if (message.kind === "event" && !isEvent(versioned)) {
    // A fixed invalid envelope lets the consumer count normalization failures safely.
    await writeLine('{"v":1,"kind":"discard"}');
    return;
  }
  const line = JSON.stringify(versioned);
  if (Buffer.byteLength(line) > maxLineBytes) {
    await writeLine('{"v":1,"kind":"discard"}');
    return;
  }
  await writeLine(line);
};

export function emit(sendMessage: Send, session: Session, value: EventDraft): Promise<void> {
  return sendMessage({
    kind: "event",
    event: { ...value, v: 1, session: session.session, origin: session.origin }
  });
}

export async function* inputLines(source: AsyncIterable<Buffer>): AsyncGenerator<string | undefined> {
  let pending = Buffer.alloc(maxLineBytes);
  let length = 0;
  let oversized = false;
  for await (const chunk of source) {
    let offset = 0;
    while (offset < chunk.length) {
      const newline = chunk.indexOf(10, offset);
      const end = newline < 0 ? chunk.length : newline;
      if (!oversized && length + end - offset <= maxLineBytes) {
        chunk.copy(pending, length, offset, end);
        length += end - offset;
      } else {
        oversized = true;
      }
      if (newline < 0) break;
      yield oversized ? undefined : pending.toString("utf8", 0, length);
      length = 0;
      oversized = false;
      offset = end + 1;
    }
  }
}
