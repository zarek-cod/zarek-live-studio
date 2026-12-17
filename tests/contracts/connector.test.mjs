import { readFile } from "node:fs/promises";
import { createRequire } from "node:module";
import { pathToFileURL } from "node:url";
import assert from "node:assert/strict";
import { test } from "node:test";
import { classify, normalize, runReal } from "../../services/tiktok-connector/dist/real.js";
import { decodeRequest, inputLines } from "../../services/tiktok-connector/dist/protocol.js";

const requireFromConnector = createRequire(new URL("../../services/tiktok-connector/package.json", import.meta.url));
const load = name => import(pathToFileURL(requireFromConnector.resolve(name)));
const { Layer } = await load("effect");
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
  assert.equal(classify({ _tag: "TikTokRequestError", message: "fetch failed" }), "network");
  assert.equal(classify({ status: 500 }), "provider");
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
  assert.deepEqual(results.map(msg => msg.state ?? msg.event.type),
    ["connected", "liveStart", "comment", "liveEnd", "ended"]);
  assert.ok(results.every(msg => validate({ v: 1, ...msg })));
  assert.equal(results[2].event.payload.text, "¡Hola desde Lima! 👋");
});

test("adaptador real distingue fuera de LIVE y cuenta no visible con proveedor de prueba", { timeout: 5000 }, async () => {
  const fake = fakeWebSocketLayer();
  const run = async options => {
    const results = [];
    await runReal(session, AbortSignal.timeout(2000), async message => { results.push(message); },
      Layer.merge(fakeTikTokWebLayer(options), fake.layer));
    return results;
  };
  assert.deepEqual(await run({ live: false }), [{ kind: "status", state: "offline", code: "offline" }]);
  assert.deepEqual(await run({ notFound: true }), [{ kind: "status", state: "error", code: "invalidAccount" }]);
  assert.equal(fake.sockets.length, 0);
});
