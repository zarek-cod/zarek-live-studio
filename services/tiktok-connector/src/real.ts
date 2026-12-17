import { createHash, randomUUID } from "node:crypto";
import { Effect, Stream, type Layer } from "effect";
import { LiveConnection, type LiveEvent, type LiveUser } from "tiklive/core";
import { emit, log, type EventDraft, type Fault, type Send, type Session, type Viewer } from "./protocol.js";

function clipped(value: string | undefined, max: number): string | undefined {
  return value ? value.slice(0, max).toWellFormed() : undefined;
}

function identifier(value: string | undefined): string | undefined {
  if (!value || value === "0") return undefined;
  return value;
}

function key(value: string): string {
  return createHash("sha256").update(value).digest("hex");
}

function publicViewer(user: LiveUser | undefined): Viewer | undefined {
  if (!user) return undefined;
  const handle = clipped(user.uniqueId, 64);
  const name = clipped(user.nickname, 128);
  const role = user.isModerator ? "moderator" : user.isSubscriber ? "subscriber"
    : user.isGifter ? "gifter" : user.isFollower ? "follower" : undefined;
  return handle || name || role ? { handle, name, role } : undefined;
}

export function normalize(event: LiveEvent, room: string): EventDraft | undefined {
  const sourceId = identifier(event.msgId);
  const base = {
    id: sourceId ? key(JSON.stringify([room, event.type, sourceId])) : randomUUID(),
    at: new Date(event.timestamp).toISOString(),
    user: "user" in event ? publicViewer(event.user) : undefined
  };
  switch (event.type) {
    case "chat":
      return { ...base, type: "comment", payload: { text: event.comment.slice(0, 2048).toWellFormed(),
        truncated: event.comment.length > 2048 ? true : undefined } };
    case "gift": {
      const group = identifier(event.groupId);
      const sender = identifier(event.user?.userId) ?? identifier(event.user?.uniqueId);
      const streakId = group && sender ? key(JSON.stringify([room, sender, event.giftId, group, event.receiver?.userId])) : undefined;
      // Some frames reuse a message ID for progress and completion.
      const id = sourceId ? key(JSON.stringify([room, event.type, sourceId, event.repeatCount, event.streaking])) : base.id;
      return { ...base, id, type: "gift", payload: { giftId: event.giftId > 0 ? String(event.giftId) : undefined,
        name: clipped(event.giftName, 128), quantity: event.repeatCount, final: !event.streaking,
        streakId, streak: event.streaking || Boolean(group),
        diamondsPerItem: event.diamondCount > 0 ? event.diamondCount : undefined } };
    }
    case "join":
    case "follow":
    case "share":
      return { ...base, type: event.type, payload: {} };
    case "like":
      return { ...base, type: "like", payload: { count: event.likeCount, total: event.totalLikeCount } };
    case "viewers":
      return { ...base, type: "viewers", payload: { count: event.viewerCount } };
    case "streamEnd":
      return { ...base, type: "liveEnd", payload: { reason: event.reason } };
    default:
      return undefined;
  }
}

export function classify(error: unknown): Fault {
  if (!error || typeof error !== "object") return "provider";
  const details = error as { _tag?: string; status?: number; rateLimited?: boolean; message?: string };
  if (details._tag === "UserOffline") return "offline";
  if (details._tag === "UserNotFound") return "invalidAccount";
  if (details.rateLimited || details.status === 429) return "rateLimit";
  if (details.status === 401 || details.status === 403 || details.status === 451) return "access";
  if (details._tag === "TikTokRequestError" && details.status === undefined) {
    if (/timed?\s*out|timeout/i.test(details.message ?? "")) return "timeout";
    if (/network|fetch failed|ENOTFOUND|ECONNRESET|EAI_AGAIN|ENETUNREACH/i.test(details.message ?? "")) return "network";
  }
  return "provider";
}

type ConnectionLayer = ReturnType<typeof LiveConnection.layer> extends Layer.Layer<infer Services>
  ? Layer.Layer<Services> : never;

export async function runReal(session: Session, signal: AbortSignal, send: Send,
  layer: ConnectionLayer = LiveConnection.layer()): Promise<void> {
  let room = "";
  let terminal = false;
  const stream = LiveConnection.connect(session.username, {
    reconnect: false, includeHistory: false, connectTimeout: "8 seconds"
  }).pipe(
    Stream.runForEach(message => Effect.promise(async () => {
      if (signal.aborted || terminal) return;
      switch (message._tag) {
        case "Connected":
          room = message.roomId;
          await send({ kind: "status", state: "connected" });
          if (message.room?.streamStartedAt && Number.isFinite(message.room.streamStartedAt)) {
            await emit(send, session, { id: "start:" + room, at: new Date(message.room.streamStartedAt).toISOString(),
              type: "liveStart", payload: {} });
          }
          break;
        case "Event": {
          const event = normalize(message.event, room);
          if (event) await emit(send, session, event);
          break;
        }
        case "Disconnected":
          terminal = true;
          if (message.reason === "streamEnd") await send({ kind: "status", state: "ended" });
          else if (message.reason === "offline") await send({ kind: "status", state: "offline", code: "offline" });
          else await send({ kind: "status", state: "error", code: "network" });
          break;
      }
    })),
    Effect.provide(layer)
  );
  try {
    await Effect.runPromise(stream, { signal });
  } catch (error) {
    if (signal.aborted || terminal) return;
    const code = classify(error);
    log("warning", code);
    await send({ kind: "status", state: code === "offline" ? "offline" : "error", code });
    return;
  }
  if (!signal.aborted && !terminal) await send({ kind: "status", state: "error", code: "provider" });
}
