import { readFile } from "node:fs/promises";
import { createRequire } from "node:module";
import { pathToFileURL } from "node:url";
import assert from "node:assert/strict";
import { channel } from "node:diagnostics_channel";
import { test } from "node:test";
import { classify, normalize, runReal } from "../../services/tiktok-connector/dist/real.js";
import { describeFailure, retryAfter } from "../../services/tiktok-connector/dist/failures.js";
import { failureReasons } from "../../services/tiktok-connector/dist/diagnostics.js";
import { decodeRequest, inputLines } from "../../services/tiktok-connector/dist/protocol.js";

const requireFromConnector = createRequire(new URL("../../services/tiktok-connector/package.json", import.meta.url));
const load = name => import(pathToFileURL(requireFromConnector.resolve(name)));
const { Cause, Effect, Layer } = await load("effect");
const { TikTokRequestError, SocketOpenFailed } = await load("tiklive/core");
const { fakeTikTokWebLayer, fakeWebSocketLayer, chatFrame, streamEndFrame } = await load("tiklive/testing");
const { Ajv } = requireFromConnector("ajv");
const ajv = new Ajv();
const schema = JSON.parse(await readFile(new URL("../../contracts/ipc-v1.schema.json", import.meta.url)));
const validate = ajv.compile(schema);
const session = { session: "20000000-0000-0000-0000-000000000001", origin: "real", username: "zarek", attempt: 0 };
const user = { userId: "123", uniqueId: "hola", nickname: "Ana", profilePictureUrl: "https://example.org/", isModerator: true };
const timestamp = Date.UTC(2026, 0, 1);

test("solicitudes válidas, versión y campos cerrados", () => {
  const packet = { v: 1, kind: "request", id: session.session, op: "open", args: session };
  assert.deepEqual(decodeRequest(JSON.stringify(packet)), packet);
  assert.equal(decodeRequest(JSON.stringify({ ...packet, v: 9 })), undefined);
  assert.equal(decodeRequest(JSON.stringify({ ...packet, args: { ...session, unexpected: "no" } })), undefined);
  assert.equal(decodeRequest("}"), undefined);
});

test("enmarcado recupera la línea siguiente después de un exceso de bytes", async () => {
  const source = [Buffer.from("x".repeat(17000)), Buffer.from("\nlínea\n")];
  const result = [];
  for await (const line of inputLines(source)) result.push(line);
  assert.deepEqual(result, [undefined, "línea"]);
});

test("normaliza comentario Unicode sin arrastrar datos del perfil", () => {
  const event = normalize({ type: "chat", timestamp, msgId: "10", user, comment: "¡Hola! 👋", emotes: [] }, "room");
  assert.deepEqual(event.payload, { text: "¡Hola! 👋", truncated: undefined });
  assert.deepEqual(event.user, { handle: "hola", name: "Ana", role: "moderator" });
  assert.equal(normalize({ type: "chat", timestamp, user, comment: "á".repeat(5000) }, "room").payload.text.length, 2048);
});

test("normaliza regalos y distingue progreso de final con el mismo ID de proveedor", () => {
  const gift = { type: "gift", timestamp, msgId: "30", user, giftId: 5655, giftName: "Rosa",
    repeatCount: 3, groupId: "1234", diamondCount: 1, streaking: true };
  const start = normalize(gift, "room");
  const end = normalize({ ...gift, streaking: false }, "room");
  assert.notEqual(start.id, end.id);
  assert.equal(start.payload.streakId, end.payload.streakId);
  assert.equal(end.payload.quantity, 3);
  assert.equal(end.payload.diamondsPerItem, 1);
  assert.equal(start.payload.final, false);
  assert.equal(end.payload.final, true);
  assert.notEqual(normalize(gift, "other-room").payload.streakId, end.payload.streakId);
});

test("normaliza entradas y eventos sin datos opcionales", () => {
  const join = normalize({ type: "join", timestamp, msgId: "20", user }, "room");
  assert.equal(join.type, "join");
  assert.deepEqual(join.payload, {});
  assert.equal(normalize({ type: "viewers", timestamp, viewerCount: 4 }, "room").user, undefined);
  assert.equal(normalize({ type: "unsupported", timestamp }, "room"), undefined);
});

test("esquema descarta tipos desconocidos, regalos inválidos y orígenes incorrectos", () => {
  const gift = { v: 1, kind: "event", event: { v: 1, id: "1", at: "2026-01-01T12:00:00.000Z",
    session: session.session, origin: "real", type: "gift", payload: { quantity: 1, final: true } } };
  assert.equal(validate(gift), true, JSON.stringify(validate.errors));
  assert.equal(validate({ ...gift, event: { ...gift.event, type: "inexistente" } }), false);
  assert.equal(validate({ ...gift, event: { ...gift.event, origin: "fake" } }), false);
  assert.equal(validate({ ...gift, event: { ...gift.event, payload: { quantity: -1, final: true } } }), false);
});

test("clasifica restricciones, cuotas, red y proveedor", () => {
  assert.equal(classify({ status: 429 }), "rateLimit");
  assert.equal(classify({ status: 403 }), "access");
  assert.equal(classify({ _tag: "TikTokRequestError", message: "fetch failed" }), "unknown");
  assert.equal(classify({ status: 500 }), "unavailable");
});

test("adaptador real recibe WebSocket local de prueba, normaliza y termina", { timeout: 5000 }, async () => {
  const fake = fakeWebSocketLayer(ws => queueMicrotask(() => ws.open()));
  const layer = Layer.merge(fakeTikTokWebLayer({ streamStartedAt: timestamp }), fake.layer);
  const results = [];
  await runReal(session, AbortSignal.timeout(4000), async message => {
    results.push(message);
    if (message.kind === "status" && message.state === "connected") {
      fake.sockets[0].receive(chatFrame("4001", "¡Hola desde Lima! 👋"));
      fake.sockets[0].receive(streamEndFrame("4002"));
    }
  }, layer);
  const messages = results.filter(msg => msg.kind !== "progress");
  assert.deepEqual(messages.map(msg => msg.state ?? msg.event.type),
    ["connected", "liveStart", "comment", "liveEnd", "ended"]);
  assert.ok(results.every(msg => validate({ v: 1, ...msg })));
  assert.equal(messages[2].event.payload.text, "¡Hola desde Lima! 👋");
  const stages = results.filter(msg => msg.kind === "progress").map(msg => msg.stage);
  assert.deepEqual(stages, ["validateUser", "resolveProfile", "checkLive", "resolveRoom",
    "prepareConnection", "webSocket", "firstMessage", "normalizeEvents", "established"]);
});

test("adaptador real distingue fuera de LIVE y cuenta no visible con proveedor de prueba", { timeout: 5000 }, async () => {
  const fake = fakeWebSocketLayer();
  const run = async options => {
    const results = [];
    await runReal(session, AbortSignal.timeout(2000), async message => { results.push(message); },
      Layer.merge(fakeTikTokWebLayer(options), fake.layer));
    return results;
  };
  assert.equal((await run({ live: false })).at(-1).code, "offline");
  assert.equal((await run({ notFound: true })).at(-1).code, "invalidAccount");
  assert.equal(fake.sockets.length, 0);
});

test("conserva causas combinadas de Effect y distingue DNS, TLS y timeout", async () => {
  const dns = new TypeError("fetch failed", { cause: new AggregateError([
    new Error("secreto"), Object.assign(new Error("dns"), { code: "EAI_AGAIN" })
  ]) });
  const exit = await Effect.runPromiseExit(Effect.failCause(
    Cause.combine(Cause.fail(new TikTokRequestError({ message: "Room lookup failed" })), Cause.die(dns))));
  assert.equal(exit._tag, "Failure");
  const classified = describeFailure({ errors: failureReasons(exit.cause) });
  assert.equal(classified.code, "dns");
  assert.equal(classified.retryable, true);
  assert.equal(describeFailure({ cause: { code: "ENOTFOUND" } }).retryable, false);
  assert.equal(classify({ cause: { code: "CERT_HAS_EXPIRED" } }), "tls");
  assert.equal(classify(new TikTokRequestError({ message: "Room lookup timed out" })), "timeout");
});

test("WebSocket ambiguo no reintenta y sólo los cierres temporales lo permiten", () => {
  const ambiguous = new SocketOpenFailed({ message: "An error occurred during Open", hosts: ["example.invalid"] });
  assert.equal(describeFailure(ambiguous).code, "webSocket");
  assert.equal(describeFailure(ambiguous).retryable, false);
  assert.equal(describeFailure(ambiguous, { closeCode: 1013 }).retryable, true);
  assert.equal(describeFailure(ambiguous, { closeCode: 1008 }).code, "restricted");
  assert.equal(describeFailure(ambiguous, { status: 403, closeCode: 1006 }).code, "access");
});

test("respeta Retry-After y detiene límites explícitos", () => {
  const now = Date.parse("2026-01-01T00:00:00Z");
  assert.equal(retryAfter("Thu, 01 Jan 2026 00:00:09 GMT", now), 9);
  assert.equal(retryAfter("120"), 120);
  assert.equal(retryAfter("<script>"), undefined);
  assert.equal(describeFailure({ status: 429 }, { retryAfter: "120" }).retryable, false);
  assert.equal(describeFailure({ status: 503 }, { retryAfter: "90000" }).retryable, false);
});

test("reproduce el HTTP 200 sin sesión anónima, sin abrir WebSocket y sin filtrar datos", async t => {
  const unexpected = "Token-privado-que-no-debe-salir";
  const transport = t.mock.method(globalThis, "fetch", async input => {
    if (new URL(input).pathname === "/api-live/user/room/") {
      return Response.json({ statusCode: 0, data: { user: { roomId: "123" }, liveRoom: { status: 2 } } });
    }
    return new Response(unexpected, { status: 200, headers: { "set-cookie": "otro=" + unexpected } });
  });
  const messages = [];
  await runReal(session, AbortSignal.timeout(3000), async msg => { messages.push(msg); });
  assert.equal(transport.mock.callCount(), 2);
  assert.deepEqual(messages.filter(msg => msg.kind === "progress").map(msg => msg.stage),
    ["validateUser", "resolveProfile", "checkLive", "resolveRoom", "prepareConnection"]);
  const result = messages.at(-1);
  assert.equal(result.code, "incompatible");
  assert.equal(result.retryable, false);
  assert.equal(result.diagnostic.httpStatus, 200);
  assert.equal(result.diagnostic.exceptionType, "TikTokRequestError");
  assert.equal(result.diagnostic.cause, "sessionUnavailable");
  assert.equal(result.diagnostic.webSocketCode, undefined);
  assert.ok(messages.every(msg => validate({ v: 1, ...msg })), JSON.stringify(validate.errors));
  assert.ok(!JSON.stringify(messages).includes(unexpected));
});

test("HTTP 503 retiene la espera en HTTPS y WebSocket y se preserva el error anidado", async t => {
  const transport = t.mock.method(globalThis, "fetch", async () =>
    new Response(null, { status: 503, headers: { "retry-after": "21" } }));
  const messages = [];
  const run = () => runReal(session, AbortSignal.timeout(2500), async msg => { messages.push(msg); });
  await run();
  assert.equal(transport.mock.callCount(), 1);
  assert.equal(messages.at(-1).code, "unavailable");
  assert.equal(messages.at(-1).retryAfterSeconds, 21);
  assert.equal(messages.at(-1).retryable, true);
  transport.mock.mockImplementation(async input => new URL(input).pathname === "/api-live/user/room/"
    ? Response.json({ statusCode: 0, data: { user: { roomId: "123" }, liveRoom: { status: 2 } } })
    : new Response(null, { headers: { "set-cookie": "ttwid=fixture" } }));
  class FailedUpgrade extends EventTarget {
    readyState = 0;
    constructor(url) {
      super();
      setImmediate(() => {
        channel("undici:request:headers").publish({
          request: { origin: new URL(url).origin, upgrade: "websocket" },
          response: { statusCode: 503, headers: [Buffer.from("Retry-After"), Buffer.from("30")] }
        });
        this.dispatchEvent(new Event("error"));
      });
    }
    close() { this.readyState = 3; }
  }
  const socket = t.mock.method(globalThis, "WebSocket", function (url) { return new FailedUpgrade(url); });
  await run();
  assert.equal(socket.mock.callCount(), 1);
  assert.equal(transport.mock.callCount(), 3);
  assert.equal(messages.at(-1).diagnostic.stage, "webSocket");
  assert.equal(messages.at(-1).diagnostic.httpStatus, 503);
  assert.equal(messages.at(-1).retryAfterSeconds, 30);
  assert.equal(messages.at(-1).retryable, true);
  transport.mock.mockImplementation(async () => {
    throw new TypeError("fetch failed", { cause: Object.assign(new Error("nombre-privado"), { code: "ENOTFOUND" }) });
  });
  await run();
  assert.equal(messages.at(-1).diagnostic.cause, "ENOTFOUND");
  assert.equal(messages.at(-1).retryable, false);
  assert.ok(!JSON.stringify(messages).includes("nombre-privado"));
});
