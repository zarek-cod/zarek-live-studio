import { setTimeout as delay } from "node:timers/promises";
import { emit, writeLine, type EventDraft, type Scenario, type Send, type Session, type Simulation } from "./protocol.js";

const normalTypes = ["comment", "gift", "join", "follow", "share", "like", "viewers"] as const;
const samples = ["¡Hola desde Lima! 👋", "Qué buena partida 🎮", "Ñandú, pingüino y café ☕", "特殊文字 ✨ «hola»"];
const epoch = Date.UTC(2026, 0, 1, 12);

function base(run: string, seed: number, index: number) {
  return { id: `sim-${run}-${seed}-${index}`, at: new Date(epoch + index * 20).toISOString(),
    user: { handle: `prueba_${(index % 31) + 1}`, name: `Prueba ${(index % 31) + 1}` } };
}

function sample(type: Scenario, index: number, run: string, seed: number): EventDraft {
  const header = base(run, seed, index);
  switch (type) {
    case "gift": return { ...header, type, payload: { quantity: 1, giftId: "1", name: "Rosa", final: true, diamondsPerItem: 1 } };
    case "join":
    case "follow":
    case "share": return { ...header, type, payload: {} };
    case "like": return { ...header, type, payload: { count: index % 5 + 1 } };
    case "viewers": return { ...header, user: undefined, type, payload: { count: 10 + index % 300 } };
    case "long": return { ...header, type: "comment", payload: { text: "á".repeat(2048), truncated: true } };
    default: return { ...header, type: "comment", payload: { text: samples[(index + seed) % samples.length] } };
  }
}

export async function simulate(session: Session, settings: Simulation, run: string,
  signal: AbortSignal, send: Send): Promise<void> {
  const { scenario, seed, count } = settings;
  const output = (event: EventDraft) => emit(send, session, event);
  switch (scenario) {
    case "crash":
      process.exit(44);
    case "invalid":
      await writeLine("{");
      await writeLine('{"v":1,"kind":"event","event":{"type":"gift","payload":{"quantity":-1}}}');
      await writeLine("x".repeat(17_000));
      return;
    case "error":
      await send({ kind: "status", state: "error", code: "provider", terminal: false });
      return;
    case "disconnect":
      await send({ kind: "status", state: "disconnected" });
      return;
    case "reconnect":
      await send({ kind: "status", state: "error", code: "network" });
      return;
    case "end":
      await output({ ...base(run, seed, 0), user: undefined, type: "liveEnd", payload: { reason: "ended" } });
      await send({ kind: "status", state: "ended" });
      return;
    case "streak": {
      const header = base(run, seed, 0);
      for (const [index, quantity, final] of [[0, 1, false], [1, 3, false], [2, 2, false], [3, 3, true], [4, 3, true]] as const) {
        signal.throwIfAborted();
        await output({ ...header, id: header.id + "-" + index, type: "gift",
          payload: { giftId: "1", name: "Rosa", quantity, final, streak: true, streakId: header.id, diamondsPerItem: 1 } });
      }
      return;
    }
    case "duplicates": {
      const event = sample("comment", 0, run, seed);
      await output(event);
      await output(event);
      await output(event);
      return;
    }
    case "outOfOrder":
      for (const index of [2, 0, 1]) await output(sample("comment", index, run, seed));
      return;
    case "normal":
    case "burst": {
      let state = seed;
      for (let index = 0; index < count; index++) {
        signal.throwIfAborted();
        state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
        const pick = index < normalTypes.length ? (index + seed) : state;
        await output(sample(normalTypes[pick % normalTypes.length], index, run, seed));
        if (scenario === "burst" && index % 100 === 99)
          await delay(20, undefined, { signal });
      }
      return;
    }
    default:
      await output(sample(scenario, 0, run, seed));
  }
}
